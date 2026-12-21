using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class SalesLogisticsAdapter(LogisticsRepository repository) : ISalesLogistics
{
    public async Task<TripFacts?> TripAsync(SalesScope scope, long id, CancellationToken ct)
    {
        repository.RequireContext(scope.Db);
        var row = await repository.FindActiveTransportTripAsync(id, ct);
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
        repository.RequireContext(scope.Db);
        var offer = await repository.FindLatestFareAsync(planId, tripId, ct);

        return offer is null
            ? null
            : new FareFacts(offer.Id, offer.PlanId, offer.TripId, offer.AmountBdt);
    }

    public async Task<BayDayFacts?> BayDayAsync(
        SalesScope scope, long id, LotFacts lot, CancellationToken ct)
    {
        repository.RequireContext(scope.Db);
        var row = await repository.FindBayDayDetailsAsync(id, ct);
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
