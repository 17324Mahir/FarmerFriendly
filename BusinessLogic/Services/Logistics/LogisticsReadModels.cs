using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Mappers;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed partial class LogisticsCapacityService
{
    public async Task<object> ManifestAsync(
        long id, CurrentActor actor, string? cursor,
        CancellationToken ct)
    {
        await LogisticsAccess.TripAsync(data, id, actor, false, ct);

        var after = MarketplaceHttp.ParseIdCursor(cursor);

        var rows = await data.ListManifestAsync(id, after, PageSize + 1, ct);
        var stored = await data.ListStoragePeriodsAsync(
            rows.Select(r => r.LineId).ToArray(), null, ct);

        var result = rows.Select(row =>
        {
            var stay = stored
                .Where(s => s.Stay.OrderLineId == row.LineId)
                .ToArray();

            var profile = stay.FirstOrDefault()?.Profile;

            return LogisticsMapper.ToHandlingLine(
                row.LineId,
                row.Source.PickupPoint,
                row.Source.NetG,
                row.Reservation.GrossG,
                row.Reservation.Crates,
                row.Reservation.State,
                row.Reservation.State == "Collected" &&
                    row.PlanState == "CancelPending",
                profile?.Id,
                profile?.ProfileCode,
                profile is null
                    ? []
                    : StorageHandlingFactory.For(profile).Checklist,
                stay.Length == 0
                    ? null
                    : stay[0].LocalDate,
                stay.Length == 0
                    ? null
                    : stay[^1].LocalDate.AddDays(1));
        }).ToList();

        return Page(result, row => row.OrderLineId);
    }

    public async Task<object> ArrivalsAsync(
        long id, CurrentActor actor, string? cursor,
        CancellationToken ct)
    {
        await LogisticsAccess.BayAsync(data, id, actor, ct);

        var after = MarketplaceHttp.ParseIdCursor(cursor);

        var lineIds = await data.ListArrivalLineIdsAsync(id, after, PageSize + 1, ct);
        var stays = await data.ListStoragePeriodsAsync(lineIds, id, ct);
        var sources = await data.MapLineSourcesAsync(lineIds, ct);

        var result = lineIds.Select(lineId =>
        {
            var periods = stays
                .Where(s => s.Stay.OrderLineId == lineId)
                .ToArray();

            var first = periods[0];

            var source = sources[lineId];

            var state =
                periods.Any(p => p.Stay.State == "Occupied")
                    ? "Occupied"
                    : periods.Any(p => p.Stay.State == "Held")
                        ? "Held"
                        : "Released";

            // Bay operators receive handling instructions,
            // never the buyer's prices or payment evidence.
            return LogisticsMapper.ToHandlingLine(
                lineId,
                "",
                source.NetG,
                first.Stay.GrossG,
                first.Stay.Crates,
                state,
                false,
                first.Profile.Id,
                first.Profile.ProfileCode,
                StorageHandlingFactory.For(first.Profile).Checklist,
                first.LocalDate,
                periods[^1].LocalDate.AddDays(1));
        }).ToList();

        return Page(result, line => line.OrderLineId);
    }
}
