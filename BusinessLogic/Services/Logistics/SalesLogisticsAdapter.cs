using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class SalesLogisticsAdapter : ISalesLogistics
{
    public async Task<TripFacts?> TripAsync(SalesScope scope, long id, CancellationToken ct)
    {
        var row = await (from trip in scope.Db.Trips.AsNoTracking()
                         join vehicle in scope.Db.Vehicles on trip.VehicleId equals vehicle.Id
                         join provider in scope.Db.Providers on vehicle.ProviderId equals provider.Id
                         where trip.Id == id && provider.Kind == "Transport" && provider.IsActive
                         select new { Trip = trip, provider.CooperativeId }).SingleOrDefaultAsync(ct);

        if (row is null) return null;

        var t = row.Trip;

        return new TripFacts(
            t.Id, row.CooperativeId, t.CoordinatorId, t.Destination,
            t.PickupFromUtc, t.PickupToUtc, t.DeliverFromUtc, t.DeliverToUtc,
            t.MaxGrossG - t.UsedGrossG, t.MaxCrates - t.UsedCrates,
            t.FareBudgetBdt - t.CommittedFareBdt, t.Status);
    }

    public async Task<FareFacts?> LatestFareAsync(
        SalesScope scope, long planId, long tripId, CancellationToken ct)
    {
        var offer = await scope.Db.FareOffers.AsNoTracking()
            .Where(f => f.PlanId == planId && f.TripId == tripId)
            .OrderByDescending(f => f.Revision)
            .FirstOrDefaultAsync(ct);

        return offer is null
            ? null
            : new FareFacts(offer.Id, offer.PlanId, offer.TripId, offer.AmountBdt);
    }

    public async Task<BayDayFacts?> BayDayAsync(
        SalesScope scope, long id, LotFacts lot, CancellationToken ct)
    {
        var row = await (from day in scope.Db.BayDays.AsNoTracking()
                         join bay in scope.Db.StorageBays on day.BayId equals bay.Id
                         join provider in scope.Db.Providers on bay.ProviderId equals provider.Id
                         join profile in scope.Db.StorageProfiles on day.ProfileId equals profile.Id
                         where day.Id == id
                         select new
                         {
                             Day = day,
                             Bay = bay,
                             Provider = provider,
                             Profile = profile
                         })
            .SingleOrDefaultAsync(ct);

        if (row is null) return null;

        var eligible =
            row.Provider.IsActive &&
            row.Provider.Kind == "Storage" &&
            row.Bay.IsActive &&
            row.Profile.ProviderId == row.Bay.ProviderId &&
            row.Provider.CooperativeId == lot.CooperativeId &&
            StorageHandlingFactory.For(row.Profile).Eligible(lot);

        return new BayDayFacts(
            row.Day.Id,
            row.Provider.CooperativeId,
            row.Bay.Id,
            row.Day.LocalDate,
            row.Profile.Id,
            row.Profile.Revision,
            row.Day.MaxGrossG - row.Day.UsedGrossG,
            row.Day.MaxCrates - row.Day.UsedCrates,
            eligible);
    }
}