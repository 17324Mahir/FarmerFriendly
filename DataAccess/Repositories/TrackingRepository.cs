using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.Repositories;

public sealed record DriverTripRow(long TripId, string Destination, string Status, DateTime DeliverFromUtc,
    long? SessionId);
public sealed record TripCoordinatorRow(int CoordinatorId, int CooperativeId);

public sealed class TrackingRepository(HarvestBridgeDbContext db)
{
    public Task<List<DriverTripRow>> ListDriverTripsAsync(int driverId, int cooperativeId, long afterId, int take,
        CancellationToken ct) =>
        (from trip in db.Trips.AsNoTracking()
         join vehicle in db.Vehicles on trip.VehicleId equals vehicle.Id
         join provider in db.Providers on vehicle.ProviderId equals provider.Id
         where trip.Id > afterId && trip.DriverId == driverId &&
             provider.CooperativeId == cooperativeId && provider.Kind == "Transport" && provider.IsActive &&
             db.ProviderStaff.Any(staff => staff.ProviderId == provider.Id && staff.UserId == driverId)
         orderby trip.Id
         select new DriverTripRow(trip.Id, trip.Destination, trip.Status, trip.DeliverFromUtc,
             trip.Status == "Dispatched"
                 ? db.TrackingSessions.Where(session => session.TripId == trip.Id &&
                         session.DriverId == driverId && session.EndedAtUtc == null &&
                         session.DriverAssignmentRevision == trip.DriverAssignmentRevision)
                     .Select(session => (long?)session.Id).SingleOrDefault()
                 : null)).Take(take).ToListAsync(ct);

    public Task<TripCoordinatorRow?> FindTripCoordinatorAsync(long tripId, CancellationToken ct) =>
        (from trip in db.Trips.AsNoTracking()
         join vehicle in db.Vehicles on trip.VehicleId equals vehicle.Id
         join provider in db.Providers on vehicle.ProviderId equals provider.Id
         where trip.Id == tripId
         select new TripCoordinatorRow(trip.CoordinatorId, provider.CooperativeId)).SingleOrDefaultAsync(ct);

    // The newest fix from the currently assigned, active driver's open session on a dispatched trip.
    public Task<TrackingSample?> FindLatestSampleAsync(long tripId, int coordinatorId, int cooperativeId,
        DateTime nowUtc, CancellationToken ct) =>
        (from sample in db.TrackingSamples.AsNoTracking()
         join session in db.TrackingSessions on sample.SessionId equals session.Id
         join trip in db.Trips on session.TripId equals trip.Id
         join vehicle in db.Vehicles on trip.VehicleId equals vehicle.Id
         join provider in db.Providers on vehicle.ProviderId equals provider.Id
         join driver in db.Users on session.DriverId equals driver.Id
         join userRole in db.UserRoles on driver.Id equals userRole.UserId
         join role in db.Roles on userRole.RoleId equals role.Id
         where trip.Id == tripId && trip.CoordinatorId == coordinatorId &&
             provider.CooperativeId == cooperativeId && provider.Kind == "Transport" && provider.IsActive &&
             trip.Status == "Dispatched" && session.EndedAtUtc == null &&
             session.DriverId == trip.DriverId &&
             session.DriverAssignmentRevision == trip.DriverAssignmentRevision &&
             driver.IsActive && driver.CooperativeId == provider.CooperativeId &&
             role.Name == ParticipantRoles.Driver &&
             db.ProviderStaff.Any(staff => staff.ProviderId == provider.Id && staff.UserId == driver.Id) &&
             sample.CapturedAtUtc >= session.StartedAtUtc && sample.CapturedAtUtc <= nowUtc
         orderby sample.CapturedAtUtc descending, sample.Id
         select sample).FirstOrDefaultAsync(ct);

    public Task<long?> FindSessionTripIdAsync(long sessionId, CancellationToken ct) =>
        db.TrackingSessions.AsNoTracking().Where(session => session.Id == sessionId)
            .Select(session => (long?)session.TripId).SingleOrDefaultAsync(ct);

    public Task<TrackingSession?> FindOpenSessionAsync(long tripId, CancellationToken ct) =>
        db.TrackingSessions.SingleOrDefaultAsync(
            session => session.TripId == tripId && session.EndedAtUtc == null, ct);

    public Task<long[]> ListOpenSessionIdsAsync(long tripId, CancellationToken ct) =>
        db.TrackingSessions.Where(session => session.TripId == tripId && session.EndedAtUtc == null)
            .OrderBy(session => session.Id).Select(session => session.Id).ToArrayAsync(ct);

    // True when this unit of work has already ended the session without saving it yet.
    public bool HasPendingClosure(long sessionId) =>
        db.TrackingSessions.Local.Any(session => session.Id == sessionId && session.EndedAtUtc is not null);

    public Task<TrackingSample?> FindSampleAsync(long sessionId, Guid sampleId, CancellationToken ct) =>
        db.TrackingSamples.SingleOrDefaultAsync(
            sample => sample.SessionId == sessionId && sample.SampleId == sampleId, ct);

    public void Add(TrackingSession session) => db.TrackingSessions.Add(session);
    public void Add(TrackingSample sample) => db.TrackingSamples.Add(sample);
    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
