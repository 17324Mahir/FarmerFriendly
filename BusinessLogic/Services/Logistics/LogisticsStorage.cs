
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed partial class LogisticsCapacityService
{
    public async Task<object> BaysAsync(
        BayQueryDto query, CurrentActor actor, CancellationToken ct)
    {
        await LogisticsAccess.ActiveAsync(
            db, actor, ct,
            ParticipantRoles.Coordinator,
            ParticipantRoles.StorageOperator);

        var after = MarketplaceHttp.ParseIdCursor(query.Cursor);

        if (query.ProfileId is <= 0 ||
            query.GrossG is <= 0 ||
            query.Crates is <= 0)
        {
            throw CapacityRules.Invalid(
                "Search identifiers and quantities must be positive.");
        }

        var hasFrom = !string.IsNullOrWhiteSpace(query.From);
        var hasUntil = !string.IsNullOrWhiteSpace(query.Until);

        if (hasFrom != hasUntil)
            throw CapacityRules.Invalid(
                "Supply both arrival and checkout dates.");

        DateOnly? from = hasFrom
            ? CapacityRules.Date(query.From!, "arrival")
            : null;

        DateOnly? until = hasUntil
            ? CapacityRules.Date(query.Until!, "checkout")
            : null;

        var numberOfDays = from.HasValue
            ? until!.Value.DayNumber - from.Value.DayNumber
            : 0;

        if (from.HasValue &&
            (numberOfDays <= 0 || numberOfDays > 366))
        {
            throw CapacityRules.Invalid(
                "Search an increasing storage stay of at most 366 days.");
        }

        var providers = ProviderIds(db, actor, "Storage");

        var bays = db.StorageBays.AsNoTracking()
            .Where(b =>
                providers.Contains(b.ProviderId) &&
                b.Id > after);

        if (actor.Role == ParticipantRoles.Coordinator)
            bays = bays.Where(b => b.IsActive);

        var eligible = db.BayDays.Where(d =>
            (!from.HasValue ||
                d.LocalDate >= from.Value &&
                d.LocalDate < until!.Value) &&
            (!query.ProfileId.HasValue ||
                d.ProfileId == query.ProfileId) &&
            (!query.GrossG.HasValue ||
                d.MaxGrossG - d.UsedGrossG >= query.GrossG) &&
            (!query.Crates.HasValue ||
                d.MaxCrates - d.UsedCrates >= query.Crates));

        if (from.HasValue)
        {
            bays = bays.Where(b =>
                eligible.Count(d => d.BayId == b.Id) == numberOfDays);
        }
        else if (query.ProfileId.HasValue ||
                 query.GrossG.HasValue ||
                 query.Crates.HasValue)
        {
            bays = bays.Where(b =>
                eligible.Any(d => d.BayId == b.Id));
        }

        var rows = await bays.OrderBy(b => b.Id)
            .Take(PageSize + 1)
            .ToListAsync(ct);

        var ids = rows.Select(b => b.Id).ToArray();

        var days = await (
            from day in eligible.AsNoTracking()
            join profile in db.StorageProfiles
                on day.ProfileId equals profile.Id
            where ids.Contains(day.BayId)
            orderby day.LocalDate, day.Id
            select new { Day = day, Profile = profile }
        ).ToListAsync(ct);

        var views = rows.Select(b =>
            BayView(
                b,
                days.Where(d => d.Day.BayId == b.Id)
                    .Select(d => DayView(d.Day, d.Profile))
                    .ToList()))
            .ToList();

        return Page(views, b => b.BayId);
    }

    public Task<CommandResponse> CreateBayAsync(
        StorageBayInput input,
        CurrentActor actor,
        IReadOnlyList<string?> keys,
        CancellationToken ct)
    {
        var value = NormalizeBay(input);
        var key = MarketplaceHttp.ParseSubmissionKey(keys);

        return commands.RunAsync(
            actor, "logistics.bay.create", null, key, value,

            async (scope, token) =>
            {
                await StorageProviderAsync(
                    scope.Db, actor, value.ProviderId, token);
            },

            async (scope, token) =>
            {
                var providerId = await StorageProviderAsync(
                    scope.Db, actor, value.ProviderId, token);

                await Repo(scope).LockProviderAsync(
                    providerId, token);

                if (await scope.Db.StorageBays.AnyAsync(
                    b => b.ProviderId == providerId &&
                         b.Code == value.Code, token))
                {
                    throw CapacityRules.Conflict(
                        "This bay code already exists.",
                        "bay_exists");
                }

                var bay = new StorageBay
                {
                    ProviderId = providerId,
                    Code = value.Code,
                    Location = value.Location,
                    IsActive = value.IsActive
                };

                scope.Db.StorageBays.Add(bay);
                await scope.Db.SaveChangesAsync(token);

                return new CommandResponse(
                    201, BayView(bay), bay.Version);
            },
            ct);
    }

    public Task<CommandResponse> EditBayAsync(
        long id,
        StorageBayInput input,
        CurrentActor actor,
        IReadOnlyList<string?> keys,
        IReadOnlyList<string?> tags,
        CancellationToken ct)
    {
        var value = NormalizeBay(input);
        var key = MarketplaceHttp.ParseSubmissionKey(keys, false);

        return commands.RunAsync(
            actor, "logistics.bay.edit", id, key, value,

            async (scope, token) =>
            {
                await Repo(scope).LockBayAsync(id, token);

                await LogisticsAccess.BayAsync(
                    scope.Db, id, actor, token);
            },

            async (scope, token) =>
            {
                var bay = await Repo(scope).LockBayAsync(id, token)
                    ?? throw CapacityRules.Missing(
                        "Storage bay not found.");

                MarketplaceHttp.RequireVersion(tags, bay.Version);

                if (value.ProviderId.HasValue &&
                    value.ProviderId != bay.ProviderId)
                {
                    throw CapacityRules.Invalid(
                        "A bay must stay with its original storage provider.");
                }

                if (await scope.Db.StorageBays.AnyAsync(
                    b => b.ProviderId == bay.ProviderId &&
                         b.Code == value.Code &&
                         b.Id != id, token))
                {
                    throw CapacityRules.Conflict(
                        "This bay code already exists.",
                        "bay_exists");
                }

                var active = await (
                    from reservation in scope.Db.StorageReservations
                    join day in scope.Db.BayDays
                        on reservation.BayDayId equals day.Id
                    where day.BayId == id &&
                          reservation.State != "Released"
                    select reservation.Id
                ).AnyAsync(token);

                if (active &&
                    (bay.Code != value.Code ||
                     bay.Location != value.Location))
                {
                    throw CapacityRules.Conflict(
                        "A booked bay retains its code and physical location.",
                        "booked_bay");
                }

                bay.Code = value.Code;
                bay.Location = value.Location;
                bay.IsActive = value.IsActive;

                await scope.Db.SaveChangesAsync(token);

                return new CommandResponse(
                    200, BayView(bay), bay.Version);
            },
            ct);
    }

    public Task<CommandResponse> PutDayAsync(
        long id,
        DateOnly date,
        BayDayInput input,
        CurrentActor actor,
        IReadOnlyList<string?> keys,
        IReadOnlyList<string?> tags,
        IReadOnlyList<string?> noneMatch,
        CancellationToken ct)
    {
        MarketplaceHttp.Positive(input.ProfileId, "profile ID");
        CapacityRules.Limits(input.MaxGrossG, input.MaxCrates);

        var key = MarketplaceHttp.ParseSubmissionKey(keys, false);

        return commands.RunAsync(
            actor,
            "logistics.day.put",
            id,
            key,
            new { Date = date, Input = input },

            async (scope, token) =>
            {
                await Repo(scope).LockBayAsync(id, token);

                await LogisticsAccess.BayAsync(
                    scope.Db, id, actor, token);
            },

            async (scope, token) =>
            {
                var bay = await Repo(scope).LockBayAsync(id, token)
                    ?? throw CapacityRules.Missing(
                        "Storage bay not found.");

                var existingId = await scope.Db.BayDays
                    .Where(d =>
                        d.BayId == id &&
                        d.LocalDate == date)
                    .Select(d => (long?)d.Id)
                    .SingleOrDefaultAsync(token);

                BayDay day;
                var created = !existingId.HasValue;

                if (created)
                {
                    if (!bay.IsActive)
                        throw CapacityRules.Conflict(
                            "This bay is closed to new business.");

                    if (tags.Count != 0)
                        throw new CommandException(
                            412,
                            "stale_version",
                            "The requested bay-day does not exist.");

                    if (noneMatch.Count == 0)
                        throw new CommandException(
                            428,
                            "precondition_required",
                            "Supply If-None-Match: * to publish a new bay-day.");

                    if (noneMatch.Count != 1 ||
                        noneMatch[0] != "*")
                    {
                        throw CapacityRules.Invalid(
                            "Use If-None-Match: * for a new bay-day.");
                    }

                    day = new BayDay
                    {
                        BayId = id,
                        LocalDate = date
                    };
                }
                else
                {
                    if (noneMatch.Count != 0)
                        throw new CommandException(
                            412,
                            "stale_version",
                            "This bay-day already exists. Reload its ETag before editing.");

                    day = await Repo(scope).LockDayAsync(
                        existingId!.Value, token)
                        ?? throw CapacityRules.Missing(
                            "Bay-day not found.");

                    MarketplaceHttp.RequireVersion(
                        tags, day.Version);

                    if (input.MaxGrossG < day.UsedGrossG ||
                        input.MaxCrates < day.UsedCrates)
                    {
                        throw CapacityRules.Conflict(
                            "Daily capacity cannot fall below existing reservations.",
                            "storage_capacity");
                    }

                    if (input.ProfileId != day.ProfileId &&
                        await scope.Db.StorageReservations.AnyAsync(
                            r => r.BayDayId == day.Id, token))
                    {
                        throw CapacityRules.Conflict(
                            "A previously booked day retains its approved handling profile.",
                            "profile_frozen");
                    }
                }

                var profile = await scope.Db.StorageProfiles
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        p => p.Id == input.ProfileId, token)
                    ?? throw CapacityRules.Missing(
                        "Storage profile not found.");

                if (profile.ProviderId != bay.ProviderId)
                    throw CapacityRules.Invalid(
                        "The bay and handling profile must belong to the same provider.");

                day.ProfileId = profile.Id;
                day.MaxGrossG = input.MaxGrossG;
                day.MaxCrates = input.MaxCrates;

                if (created)
                    scope.Db.BayDays.Add(day);

                await scope.Db.SaveChangesAsync(token);

                return new CommandResponse(
                    created ? 201 : 200,
                    DayView(day, profile),
                    day.Version);
            },
            ct);
    }

    private static StorageBayInput NormalizeBay(
        StorageBayInput input)
    {
        if (input.ProviderId.HasValue)
            MarketplaceHttp.Positive(
                input.ProviderId.Value, "provider ID");

        return input with
        {
            Code = MarketplaceHttp.RequiredText(
                input.Code, 40, "Bay code").ToUpperInvariant(),

            Location = MarketplaceHttp.RequiredText(
                input.Location, 160, "Location")
        };
    }
}
