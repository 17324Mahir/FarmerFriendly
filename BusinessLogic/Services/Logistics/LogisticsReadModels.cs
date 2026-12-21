
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed partial class LogisticsCapacityService
{
    public async Task<object> ManifestAsync(
        long id, CurrentActor actor, string? cursor,
        CancellationToken ct)
    {
        await LogisticsAccess.TripAsync(
            db, id, actor, false, ct);

        var after = MarketplaceHttp.ParseIdCursor(cursor);

        var rows = await (
            from reservation in db.TripReservations.AsNoTracking()
            join line in db.Set<OrderLine>()
                on reservation.OrderLineId equals line.Id
            join quote in db.Set<QuoteLine>()
                on line.QuoteLineId equals quote.Id
            join order in db.Set<SalesOrder>()
                on line.OrderId equals order.Id
            join plan in db.Set<SalesPlan>()
                on order.PlanId equals plan.Id
            where reservation.TripId == id && line.Id > after
            orderby line.Id
            select new
            {
                Reservation = reservation,
                Source = quote,
                LineId = line.Id,
                PlanState = plan.State
            }
        ).Take(PageSize + 1).ToListAsync(ct);

        var lineIds = rows.Select(r => r.LineId).ToArray();

        var stored = await (
            from stay in db.StorageReservations.AsNoTracking()
            join day in db.BayDays
                on stay.BayDayId equals day.Id
            join profile in db.StorageProfiles
                on stay.ProfileId equals profile.Id
            where lineIds.Contains(stay.OrderLineId)
            orderby day.LocalDate
            select new
            {
                stay.OrderLineId,
                day.LocalDate,
                Profile = profile
            }
        ).ToListAsync(ct);

        var result = rows.Select(row =>
        {
            var stay = stored
                .Where(s => s.OrderLineId == row.LineId)
                .ToArray();

            var profile = stay.FirstOrDefault()?.Profile;

            return new HandlingLineView(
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
        await LogisticsAccess.BayAsync(
            db, id, actor, ct);

        var after = MarketplaceHttp.ParseIdCursor(cursor);

        var lineIds = await (
            from stay in db.StorageReservations
            join day in db.BayDays
                on stay.BayDayId equals day.Id
            where day.BayId == id &&
                  stay.OrderLineId > after
            select stay.OrderLineId
        ).Distinct()
         .OrderBy(value => value)
         .Take(PageSize + 1)
         .ToArrayAsync(ct);

        var stays = await (
            from stay in db.StorageReservations.AsNoTracking()
            join day in db.BayDays
                on stay.BayDayId equals day.Id
            join profile in db.StorageProfiles
                on stay.ProfileId equals profile.Id
            where day.BayId == id &&
                  lineIds.Contains(stay.OrderLineId)
            orderby day.LocalDate
            select new
            {
                Stay = stay,
                day.LocalDate,
                Profile = profile
            }
        ).ToListAsync(ct);

        var lines = await (
            from line in db.Set<OrderLine>().AsNoTracking()
            join quote in db.Set<QuoteLine>()
                on line.QuoteLineId equals quote.Id
            where lineIds.Contains(line.Id)
            select new
            {
                line.Id,
                Source = quote
            }
        ).ToListAsync(ct);

        var result = lineIds.Select(lineId =>
        {
            var periods = stays
                .Where(s => s.Stay.OrderLineId == lineId)
                .ToArray();

            var first = periods[0];

            var source = lines.Single(
                l => l.Id == lineId).Source;

            var state =
                periods.Any(p => p.Stay.State == "Occupied")
                    ? "Occupied"
                    : periods.Any(p => p.Stay.State == "Held")
                        ? "Held"
                        : "Released";

            // Bay operators receive handling instructions,
            // never the buyer's prices or payment evidence.
            return new HandlingLineView(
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
