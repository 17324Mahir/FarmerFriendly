using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.Repositories;

// A null StaffUserId means a coordinator, who sees every active provider in the cooperative.
public sealed record ProviderScope(int CooperativeId, string Kind, int? StaffUserId);

public sealed record TripSearch(ProviderScope Providers, long AfterId, int Take, int? CoordinatorId = null,
    string? Destination = null, DateTime? DeliverFromUtc = null, DateTime? DeliverToUtc = null,
    long? GrossG = null, int? Crates = null);

public sealed record BaySearch(ProviderScope Providers, long AfterId, int Take, bool ActiveOnly,
    DateOnly? From = null, DateOnly? Until = null, long? ProfileId = null, long? GrossG = null, int? Crates = null);

public sealed record TripPlan(long TripId, long PlanId);
public sealed record BayDayProfile(BayDay Day, StorageProfile Profile);
public sealed record PlanDemand(long PlanId, long RequestedG, DateTime DeliveryStartUtc, DateTime DeliveryEndUtc);
public sealed record PlanLoad(long PlanId, long GrossG, int Crates);
public sealed record ManifestLine(long LineId, TripReservation Reservation, QuoteLine Source, string PlanState);
public sealed record StoragePeriod(StorageReservation Stay, DateOnly LocalDate, StorageProfile Profile);
public sealed record TripOwner(Trip Trip, int CooperativeId);
public sealed record BayDayDetails(BayDay Day, StorageBay Bay, Provider Provider, StorageProfile Profile);
public sealed record DriverReadModel(int Id, string DisplayName);

// Published fleet, trips, fares and storage capacity.
public sealed partial class LogisticsRepository
{
    public Task<List<Provider>> ListProvidersAsync(int cooperativeId, string? kind, int? staffUserId,
        CancellationToken ct) =>
        Db.Providers.AsNoTracking()
            .Where(p => p.CooperativeId == cooperativeId && p.IsActive &&
                (kind == null || p.Kind == kind) &&
                (staffUserId == null || Db.ProviderStaff.Any(s => s.ProviderId == p.Id && s.UserId == staffUserId)))
            .OrderBy(p => p.Id).ToListAsync(ct);

    public Task<long[]> ListProviderIdsAsync(ProviderScope scope, int take, CancellationToken ct) =>
        ProviderIds(scope).OrderBy(id => id).Take(take).ToArrayAsync(ct);

    public Task<List<DriverReadModel>> ListDriversAsync(
        ProviderScope scope, long? providerId, long afterId, int take, CancellationToken ct)
    {
        var providers = ProviderIds(scope);
        var driverRoles = Db.Roles
            .Where(role => role.Name == ParticipantRoles.Driver)
            .Select(role => role.Id);

        return Db.Users.AsNoTracking()
            .Where(user => user.IsActive && user.CooperativeId == scope.CooperativeId &&
                user.Id > afterId &&
                Db.UserRoles.Any(membership =>
                    membership.UserId == user.Id && driverRoles.Contains(membership.RoleId)) &&
                Db.ProviderStaff.Any(staff =>
                    staff.UserId == user.Id && providers.Contains(staff.ProviderId) &&
                    (!providerId.HasValue || staff.ProviderId == providerId.Value)))
            .OrderBy(user => user.Id)
            .Take(take)
            .Select(user => new DriverReadModel(user.Id, user.DisplayName))
            .ToListAsync(ct);
    }

    public Task<List<Vehicle>> ListVehiclesAsync(ProviderScope scope, long? providerId, long afterId, int take,
        CancellationToken ct)
    {
        var providers = ProviderIds(scope);
        return Db.Vehicles.AsNoTracking()
            .Where(v => providers.Contains(v.ProviderId) && v.Id > afterId &&
                (!providerId.HasValue || v.ProviderId == providerId))
            .OrderBy(v => v.Id).Take(take).ToListAsync(ct);
    }

    public Task<bool> VehicleExistsAsync(long providerId, string registration, CancellationToken ct) =>
        Db.Vehicles.AnyAsync(v => v.ProviderId == providerId && v.Registration == registration, ct);

    public Task<bool> IsActiveCropAsync(long cropId, CancellationToken ct) =>
        Db.Crops.AnyAsync(c => c.Id == cropId && c.IsActive, ct);

    public Task<List<StorageProfile>> ListProfilesAsync(ProviderScope scope, long? providerId, long? cropId,
        long afterId, int take, CancellationToken ct)
    {
        var providers = ProviderIds(scope);
        return Db.StorageProfiles.AsNoTracking()
            .Where(p => providers.Contains(p.ProviderId) && p.Id > afterId &&
                (!providerId.HasValue || p.ProviderId == providerId) &&
                (!cropId.HasValue || p.CropId == cropId))
            .OrderBy(p => p.Id).Take(take).ToListAsync(ct);
    }

    public Task<StorageProfile?> FindProfileAsync(long id, CancellationToken ct) =>
        Db.StorageProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);

    public async Task<int> LatestProfileRevisionAsync(long providerId, string code, CancellationToken ct) =>
        await Db.StorageProfiles.Where(p => p.ProviderId == providerId && p.ProfileCode == code)
            .OrderByDescending(p => p.Revision).Select(p => (int?)p.Revision).FirstOrDefaultAsync(ct) ?? 0;

    public Task<List<Trip>> SearchTripsAsync(TripSearch search, CancellationToken ct)
    {
        var providers = ProviderIds(search.Providers);
        var vehicles = Db.Vehicles.Where(v => providers.Contains(v.ProviderId)).Select(v => v.Id);
        var trips = Db.Trips.AsNoTracking().Where(t => vehicles.Contains(t.VehicleId) && t.Id > search.AfterId);

        if (search.CoordinatorId.HasValue)
            trips = trips.Where(t => t.CoordinatorId == search.CoordinatorId.Value);
        if (search.Destination is not null)
            trips = trips.Where(t => t.Destination == search.Destination);
        if (search.DeliverFromUtc.HasValue)
            trips = trips.Where(t => t.DeliverToUtc > search.DeliverFromUtc.Value);
        if (search.DeliverToUtc.HasValue)
            trips = trips.Where(t => t.DeliverFromUtc < search.DeliverToUtc.Value);
        if (search.GrossG.HasValue)
            trips = trips.Where(t => t.Status == "Open" && t.MaxGrossG - t.UsedGrossG >= search.GrossG.Value);
        if (search.Crates.HasValue)
            trips = trips.Where(t => t.Status == "Open" && t.MaxCrates - t.UsedCrates >= search.Crates.Value);

        return trips.OrderBy(t => t.Id).Take(search.Take).ToListAsync(ct);
    }

    public Task<List<TripPlan>> ListBookedPlansAsync(IReadOnlyList<long> tripIds, CancellationToken ct) =>
        (from reservation in Db.TripReservations
         join line in Db.Set<OrderLine>() on reservation.OrderLineId equals line.Id
         join order in Db.Set<SalesOrder>() on line.OrderId equals order.Id
         where tripIds.Contains(reservation.TripId) && reservation.State != "Released"
         select new { reservation.TripId, order.PlanId }).Distinct()
            .Select(row => new TripPlan(row.TripId, row.PlanId)).ToListAsync(ct);

    public Task<bool> HasActiveTripReservationsAsync(long tripId, CancellationToken ct) =>
        Db.TripReservations.AnyAsync(r => r.TripId == tripId && r.State != "Released", ct);

    public Task<TripOwner?> FindActiveTransportTripAsync(long id, CancellationToken ct) =>
        (from trip in Db.Trips.AsNoTracking()
         join vehicle in Db.Vehicles on trip.VehicleId equals vehicle.Id
         join provider in Db.Providers on vehicle.ProviderId equals provider.Id
         where trip.Id == id && provider.Kind == "Transport" && provider.IsActive
         select new TripOwner(trip, provider.CooperativeId)).SingleOrDefaultAsync(ct);

    public Task<SalesPlan?> FindPlanAsync(long id, CancellationToken ct) =>
        Db.Set<SalesPlan>().SingleOrDefaultAsync(p => p.Id == id, ct);

    public Task<List<SalesPlan>> ListPlansAwaitingFareAsync(long tripId, long afterId, int take, CancellationToken ct) =>
        Db.Set<SalesPlan>().AsNoTracking()
            .Where(p => p.TripId == tripId && p.Id > afterId && (p.State == "Draft" || p.State == "Quoted"))
            .OrderBy(p => p.Id).Take(take).ToListAsync(ct);

    public Task<List<PlanDemand>> ListPlanDemandAsync(IReadOnlyList<long> planIds, CancellationToken ct) =>
        (from member in Db.Set<PlanRequest>()
         join request in Db.Requests on member.RequestId equals request.Id
         where planIds.Contains(member.PlanId) && member.IsActive
         select new PlanDemand(member.PlanId, request.RequestedG, request.DeliveryStartUtc, request.DeliveryEndUtc))
            .ToListAsync(ct);

    public Task<List<PlanLoad>> ListQuotedLoadsAsync(IReadOnlyList<long> planIds, CancellationToken ct) =>
        (from member in Db.Set<PlanRequest>()
         join plan in Db.Set<SalesPlan>() on member.PlanId equals plan.Id
         join quote in Db.Set<QuoteVersion>() on member.Id equals quote.PlanRequestId
         join line in Db.Set<QuoteLine>() on quote.Id equals line.QuoteVersionId
         where planIds.Contains(plan.Id) && member.IsActive && plan.State == "Quoted" && quote.Round == plan.Round
         select new PlanLoad(plan.Id, line.GrossG, line.Crates)).ToListAsync(ct);

    // Newest revision first.
    public Task<List<FareOffer>> ListFareOffersAsync(long tripId, IReadOnlyList<long> planIds, CancellationToken ct) =>
        Db.FareOffers.AsNoTracking().Where(f => f.TripId == tripId && planIds.Contains(f.PlanId))
            .OrderByDescending(f => f.Revision).ToListAsync(ct);

    public Task<FareOffer?> FindFareAsync(long id, CancellationToken ct) =>
        Db.FareOffers.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct);

    public Task<FareOffer?> FindLatestFareAsync(long planId, long tripId, CancellationToken ct) =>
        Db.FareOffers.AsNoTracking().Where(f => f.PlanId == planId && f.TripId == tripId)
            .OrderByDescending(f => f.Revision).FirstOrDefaultAsync(ct);

    public async Task<int> LatestFareRevisionAsync(long planId, CancellationToken ct) =>
        await Db.FareOffers.Where(f => f.PlanId == planId)
            .OrderByDescending(f => f.Revision).Select(f => (int?)f.Revision).FirstOrDefaultAsync(ct) ?? 0;

    // A stay search returns only bays with suitable capacity on every requested night.
    public async Task<(List<StorageBay> Bays, List<BayDayProfile> Days)> SearchBaysAsync(
        BaySearch search, CancellationToken ct)
    {
        var providers = ProviderIds(search.Providers);
        var bays = Db.StorageBays.AsNoTracking()
            .Where(b => providers.Contains(b.ProviderId) && b.Id > search.AfterId);
        if (search.ActiveOnly)
            bays = bays.Where(b => b.IsActive);

        var (from, until, profileId, grossG, crates) =
            (search.From, search.Until, search.ProfileId, search.GrossG, search.Crates);
        var eligible = Db.BayDays.Where(d =>
            (!from.HasValue || d.LocalDate >= from.Value && d.LocalDate < until!.Value) &&
            (!profileId.HasValue || d.ProfileId == profileId) &&
            (!grossG.HasValue || d.MaxGrossG - d.UsedGrossG >= grossG) &&
            (!crates.HasValue || d.MaxCrates - d.UsedCrates >= crates));

        if (from.HasValue)
        {
            var nights = until!.Value.DayNumber - from.Value.DayNumber;
            bays = bays.Where(b => eligible.Count(d => d.BayId == b.Id) == nights);
        }
        else if (profileId.HasValue || grossG.HasValue || crates.HasValue)
        {
            bays = bays.Where(b => eligible.Any(d => d.BayId == b.Id));
        }

        var rows = await bays.OrderBy(b => b.Id).Take(search.Take).ToListAsync(ct);
        var ids = rows.Select(b => b.Id).ToArray();
        var days = await (from day in eligible.AsNoTracking()
                          join profile in Db.StorageProfiles on day.ProfileId equals profile.Id
                          where ids.Contains(day.BayId)
                          orderby day.LocalDate, day.Id
                          select new BayDayProfile(day, profile)).ToListAsync(ct);
        return (rows, days);
    }

    public Task<bool> BayCodeExistsAsync(long providerId, string code, long? exceptBayId, CancellationToken ct) =>
        Db.StorageBays.AnyAsync(b => b.ProviderId == providerId && b.Code == code &&
            (exceptBayId == null || b.Id != exceptBayId), ct);

    public Task<bool> HasActiveBayReservationsAsync(long bayId, CancellationToken ct) =>
        (from reservation in Db.StorageReservations
         join day in Db.BayDays on reservation.BayDayId equals day.Id
         where day.BayId == bayId && reservation.State != "Released"
         select reservation.Id).AnyAsync(ct);

    public Task<long?> FindBayDayIdAsync(long bayId, DateOnly date, CancellationToken ct) =>
        Db.BayDays.Where(d => d.BayId == bayId && d.LocalDate == date)
            .Select(d => (long?)d.Id).SingleOrDefaultAsync(ct);

    // Includes released history, because a booked day keeps its profile.
    public Task<bool> HasBayDayHistoryAsync(long bayDayId, CancellationToken ct) =>
        Db.StorageReservations.AnyAsync(r => r.BayDayId == bayDayId, ct);

    public Task<BayDayDetails?> FindBayDayDetailsAsync(long id, CancellationToken ct) =>
        (from day in Db.BayDays.AsNoTracking()
         join bay in Db.StorageBays on day.BayId equals bay.Id
         join provider in Db.Providers on bay.ProviderId equals provider.Id
         join profile in Db.StorageProfiles on day.ProfileId equals profile.Id
         where day.Id == id
         select new BayDayDetails(day, bay, provider, profile)).SingleOrDefaultAsync(ct);

    public Task<List<ManifestLine>> ListManifestAsync(long tripId, long afterLineId, int take, CancellationToken ct) =>
        (from reservation in Db.TripReservations.AsNoTracking()
         join line in Db.Set<OrderLine>() on reservation.OrderLineId equals line.Id
         join quote in Db.Set<QuoteLine>() on line.QuoteLineId equals quote.Id
         join order in Db.Set<SalesOrder>() on line.OrderId equals order.Id
         join plan in Db.Set<SalesPlan>() on order.PlanId equals plan.Id
         where reservation.TripId == tripId && line.Id > afterLineId
         orderby line.Id
         select new ManifestLine(line.Id, reservation, quote, plan.State)).Take(take).ToListAsync(ct);

    public Task<long[]> ListArrivalLineIdsAsync(long bayId, long afterLineId, int take, CancellationToken ct) =>
        (from stay in Db.StorageReservations
         join day in Db.BayDays on stay.BayDayId equals day.Id
         where day.BayId == bayId && stay.OrderLineId > afterLineId
         select stay.OrderLineId).Distinct().OrderBy(id => id).Take(take).ToArrayAsync(ct);

    // In date order. A null bay returns the lines' stays wherever they are booked.
    public Task<List<StoragePeriod>> ListStoragePeriodsAsync(IReadOnlyList<long> lineIds, long? bayId,
        CancellationToken ct) =>
        (from stay in Db.StorageReservations.AsNoTracking()
         join day in Db.BayDays on stay.BayDayId equals day.Id
         join profile in Db.StorageProfiles on stay.ProfileId equals profile.Id
         where lineIds.Contains(stay.OrderLineId) && (bayId == null || day.BayId == bayId)
         orderby day.LocalDate
         select new StoragePeriod(stay, day.LocalDate, profile)).ToListAsync(ct);

    public async Task<Dictionary<long, QuoteLine>> MapLineSourcesAsync(IReadOnlyList<long> lineIds, CancellationToken ct)
    {
        var rows = await (from line in Db.Set<OrderLine>().AsNoTracking()
                          join quote in Db.Set<QuoteLine>() on line.QuoteLineId equals quote.Id
                          where lineIds.Contains(line.Id)
                          select new { line.Id, Source = quote }).ToListAsync(ct);
        return rows.ToDictionary(row => row.Id, row => row.Source);
    }

    public void Add(Vehicle vehicle) => Db.Vehicles.Add(vehicle);
    public void Add(StorageProfile profile) => Db.StorageProfiles.Add(profile);
    public void Add(Trip trip) => Db.Trips.Add(trip);
    public void Add(FareOffer offer) => Db.FareOffers.Add(offer);
    public void Add(StorageBay bay) => Db.StorageBays.Add(bay);
    public void Add(BayDay day) => Db.BayDays.Add(day);

    private IQueryable<long> ProviderIds(ProviderScope scope) =>
        Db.Providers.Where(p => p.CooperativeId == scope.CooperativeId && p.Kind == scope.Kind && p.IsActive &&
                (scope.StaffUserId == null ||
                 Db.ProviderStaff.Any(s => s.ProviderId == p.Id && s.UserId == scope.StaffUserId)))
            .Select(p => p.Id);
}
