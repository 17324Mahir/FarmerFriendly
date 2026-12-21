using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed partial class LogisticsCapacityService
{
    public async Task<object> ProvidersAsync(
        CurrentActor actor, CancellationToken ct)
    {
        await LogisticsAccess.ActiveAsync(data, actor, ct,
            ParticipantRoles.Coordinator,
            ParticipantRoles.TransportOperator,
            ParticipantRoles.StorageOperator);

        var coordinator = actor.Role == ParticipantRoles.Coordinator;
        var kind = actor.Role switch
        {
            ParticipantRoles.TransportOperator => "Transport",
            ParticipantRoles.StorageOperator => "Storage",
            _ => null
        };
        var providers = await data.ListProvidersAsync(
            actor.CooperativeId, kind, coordinator ? null : actor.UserId, ct);

        return new
        {
            Items = providers.Select(p => new
                {
                    ProviderId = p.Id,
                    p.Name,
                    p.Kind
                })
                .ToArray(),

            NextCursor = (string?)null
        };
    }

    public async Task<object> VehiclesAsync(
        CurrentActor actor,
        long? providerId,
        string? cursor,
        CancellationToken ct)
    {
        await LogisticsAccess.ActiveAsync(data, actor, ct,
            ParticipantRoles.Coordinator,
            ParticipantRoles.TransportOperator);

        if (providerId.HasValue)
            MarketplaceHttp.Positive(providerId.Value, "provider ID");

        var after = MarketplaceHttp.ParseIdCursor(cursor);
        var vehicles = await data.ListVehiclesAsync(
            Providers(actor, "Transport"), providerId, after, PageSize + 1, ct);

        var rows = vehicles.Select(v => new
            {
                VehicleId = v.Id,
                v.ProviderId,
                v.Registration,
                v.RatedGrossG,
                v.RatedCrates
            })
            .ToList();

        return Page(rows, v => v.VehicleId);
    }

    public Task<CommandResponse> CreateVehicleAsync(
        VehicleInput input,
        CurrentActor actor,
        IReadOnlyList<string?> keys,
        CancellationToken ct)
    {
        MarketplaceHttp.Positive(input.ProviderId, "provider ID");
        CapacityRules.Limits(input.RatedGrossG, input.RatedCrates);

        var value = input with
        {
            Registration = MarketplaceHttp.RequiredText(
                input.Registration, 32, "Registration")
                .ToUpperInvariant()
        };

        var key = MarketplaceHttp.ParseSubmissionKey(keys);

        return commands.RunAsync(
            actor, "logistics.vehicle.create", null, key, value,

            async (scope, token) =>
            {
                await LogisticsAccess.ProviderAsync(Repo(scope), value.ProviderId,
                    actor, "Transport", token);
            },

            async (scope, token) =>
            {
                await Repo(scope).LockProviderAsync(
                    value.ProviderId, token);

                if (await Repo(scope).VehicleExistsAsync(
                    value.ProviderId, value.Registration, token))
                {
                    throw CapacityRules.Conflict(
                        "This vehicle registration already exists.",
                        "vehicle_exists");
                }

                var vehicle = new Vehicle
                {
                    ProviderId = value.ProviderId,
                    Registration = value.Registration,
                    RatedGrossG = value.RatedGrossG,
                    RatedCrates = value.RatedCrates
                };

                Repo(scope).Add(vehicle);
                await Repo(scope).SaveChangesAsync(token);

                return new CommandResponse(
                    201,
                    new
                    {
                        VehicleId = vehicle.Id,
                        vehicle.ProviderId,
                        vehicle.Registration,
                        vehicle.RatedGrossG,
                        vehicle.RatedCrates,
                        Etag = MarketplaceHttp.Tag(vehicle.Version)
                    },
                    vehicle.Version);
            },
            ct);
    }

    public async Task<object> ProfilesAsync(
        CurrentActor actor,
        long? providerId,
        long? cropId,
        string? cursor,
        CancellationToken ct)
    {
        await LogisticsAccess.ActiveAsync(data, actor, ct,
            ParticipantRoles.Coordinator,
            ParticipantRoles.StorageOperator);

        if (providerId.HasValue)
            MarketplaceHttp.Positive(providerId.Value, "provider ID");

        if (cropId.HasValue)
            MarketplaceHttp.Positive(cropId.Value, "crop ID");

        var after = MarketplaceHttp.ParseIdCursor(cursor);
        var rows = await data.ListProfilesAsync(
            Providers(actor, "Storage"), providerId, cropId, after, PageSize + 1, ct);

        var page = rows.Select(p => new
        {
            ProfileId = p.Id,
            p.ProviderId,
            p.CropId,
            p.ProfileCode,
            p.Revision,
            p.FactoryKind,
            Checklist = StorageHandlingFactory.For(p).Checklist
        }).ToList();

        return Page(page, p => p.ProfileId);
    }

    public Task<CommandResponse> CreateProfileAsync(
        StorageProfileInput input,
        CurrentActor actor,
        IReadOnlyList<string?> keys,
        CancellationToken ct)
    {
        MarketplaceHttp.Positive(input.ProviderId, "provider ID");
        MarketplaceHttp.Positive(input.CropId, "crop ID");

        if (input.ExpectedRevision < 0 ||
            input.ExpectedRevision == int.MaxValue)
        {
            throw CapacityRules.Invalid(
                "Supply a valid previous profile revision.");
        }

        var value = input with
        {
            ProfileCode = MarketplaceHttp.RequiredText(
                input.ProfileCode, 40, "Profile code")
                .ToUpperInvariant(),

            FactoryKind = MarketplaceHttp.RequiredText(
                input.FactoryKind, 40, "Factory kind")
        };

        if (value.FactoryKind is not ("VentilatedCrates" or "CoveredDry"))
        {
            throw CapacityRules.Invalid(
                "Choose VentilatedCrates or CoveredDry.");
        }

        if (value.ProfileCode.Any(character =>
            !char.IsAsciiLetterOrDigit(character) &&
            character is not ('-' or '_')))
        {
            throw CapacityRules.Invalid(
                "Use letters, numbers, hyphens or underscores in the profile code.");
        }

        var key = MarketplaceHttp.ParseSubmissionKey(keys);

        return commands.RunAsync(
            actor, "logistics.profile.create", null, key, value,

            async (scope, token) =>
            {
                await LogisticsAccess.ProviderAsync(Repo(scope), value.ProviderId,
                    actor, "Storage", token);
            },

            async (scope, token) =>
            {
                await Repo(scope).LockProviderAsync(
                    value.ProviderId, token);

                if (!await Repo(scope).IsActiveCropAsync(value.CropId, token))
                {
                    throw CapacityRules.Invalid(
                        "Choose an active crop for this handling profile.");
                }

                var revision = await Repo(scope).LatestProfileRevisionAsync(
                    value.ProviderId, value.ProfileCode, token);

                if (revision != value.ExpectedRevision)
                {
                    throw CapacityRules.Conflict(
                        "The profile has a newer revision. Reload it before approving a replacement.",
                        "profile_revision");
                }

                var profile = new StorageProfile
                {
                    ProviderId = value.ProviderId,
                    CropId = value.CropId,
                    ProfileCode = value.ProfileCode,
                    FactoryKind = value.FactoryKind,
                    Revision = revision + 1
                };

                Repo(scope).Add(profile);
                await Repo(scope).SaveChangesAsync(token);

                return new CommandResponse(
                    201,
                    new
                    {
                        ProfileId = profile.Id,
                        profile.ProviderId,
                        profile.CropId,
                        profile.ProfileCode,
                        profile.Revision,
                        profile.FactoryKind,
                        Checklist = StorageHandlingFactory.For(profile).Checklist
                    });
            },
            ct);
    }
}
