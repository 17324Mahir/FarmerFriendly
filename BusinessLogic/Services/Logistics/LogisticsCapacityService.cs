
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed partial class LogisticsCapacityService : ILogisticsCapacityService
{
    private const int PageSize = 50;

    private readonly HarvestBridgeDbContext db;
    private readonly ICommandRunner commands;
    private readonly ITripCoordinatorAssignment assignment;
    private readonly TimeProvider clock;

    public LogisticsCapacityService(
        HarvestBridgeDbContext db,
        ICommandRunner commands,
        ITripCoordinatorAssignment assignment,
        TimeProvider clock)
    {
        this.db = db;
        this.commands = commands;
        this.assignment = assignment;
        this.clock = clock;
    }

    private static LogisticsRepository Repo(CommandScope scope) =>
        scope.Services.GetRequiredService<LogisticsRepository>();

    private static SalesScope Sales(CommandScope scope) =>
        new(
            scope.Db,
            scope.Services,
            scope.Services.GetRequiredService<SalesRepository>());

    private static PageDto<T> Page<T>(
        IReadOnlyList<T> rows,
        Func<T, long> id) => new()
        {
            Items = rows.Take(PageSize).ToList(),
            NextCursor = rows.Count > PageSize
            ? MarketplaceHttp.MakeIdCursor(id(rows[PageSize - 1]))
            : null
        };

    private static TripView TripView(
        Trip trip,
        IReadOnlyList<long>? plans = null) => new(
        trip.Id,
        trip.VehicleId,
        trip.CoordinatorId,
        trip.DriverId,
        trip.DriverAssignmentRevision,
        trip.Destination,
        trip.PickupFromUtc,
        trip.PickupToUtc,
        trip.DeliverFromUtc,
        trip.DeliverToUtc,
        trip.MaxGrossG,
        trip.MaxCrates,
        trip.MaxGrossG - trip.UsedGrossG,
        trip.MaxCrates - trip.UsedCrates,
        trip.FareBudgetBdt,
        trip.CommittedFareBdt,
        trip.Status,
        MarketplaceHttp.Tag(trip.Version),
        plans ?? []);

    private static StorageBayView BayView(
        StorageBay bay,
        IReadOnlyList<BayDayView>? days = null) => new(
        bay.Id,
        bay.ProviderId,
        bay.Code,
        bay.Location,
        bay.IsActive,
        MarketplaceHttp.Tag(bay.Version),
        days ?? []);

    private static BayDayView DayView(
        BayDay day,
        StorageProfile profile) => new(
        day.Id,
        day.LocalDate,
        day.ProfileId,
        profile.ProfileCode,
        day.MaxGrossG,
        day.MaxCrates,
        day.MaxGrossG - day.UsedGrossG,
        day.MaxCrates - day.UsedCrates,
        MarketplaceHttp.Tag(day.Version));

    private static IQueryable<long> ProviderIds(
        HarvestBridgeDbContext context,
        CurrentActor actor,
        string kind)
    {
        var query = context.Providers.Where(p =>
            p.CooperativeId == actor.CooperativeId &&
            p.Kind == kind &&
            p.IsActive);

        if (actor.Role != ParticipantRoles.Coordinator)
        {
            query = query.Where(p =>
                context.ProviderStaff.Any(s =>
                    s.ProviderId == p.Id &&
                    s.UserId == actor.UserId));
        }

        return query.Select(p => p.Id);
    }

    private static async Task<long> StorageProviderAsync(
        HarvestBridgeDbContext context,
        CurrentActor actor,
        long? requested,
        CancellationToken ct)
    {
        if (requested.HasValue)
        {
            MarketplaceHttp.Positive(requested.Value, "provider ID");

            await LogisticsAccess.ProviderAsync(
                context, requested.Value, actor, "Storage", ct);

            return requested.Value;
        }

        await LogisticsAccess.ActiveAsync(
            context, actor, ct, ParticipantRoles.StorageOperator);

        var ids = await ProviderIds(context, actor, "Storage")
            .Take(2)
            .ToArrayAsync(ct);

        if (ids.Length != 1)
            throw CapacityRules.Invalid(
                "Select one of your storage providers.");

        return ids[0];
    }
}
