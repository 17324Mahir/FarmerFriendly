using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.Repositories;

// Facts the business tier needs to decide who may use a logistics resource.
public sealed partial class LogisticsRepository
{
    public bool HasActiveTransaction => Db.Database.CurrentTransaction is not null;

    public Task SaveChangesAsync(CancellationToken ct) => Db.SaveChangesAsync(ct);

    public Task<bool> HasActiveRoleAsync(int userId, int cooperativeId, string role, CancellationToken ct) =>
        ActiveUsers(cooperativeId, role).AnyAsync(id => id == userId, ct);

    public Task<int[]> ListActiveUserIdsAsync(int cooperativeId, string role, int take, CancellationToken ct) =>
        ActiveUsers(cooperativeId, role).Distinct().OrderBy(id => id).Take(take).ToArrayAsync(ct);

    public Task<Provider?> FindProviderAsync(long id, CancellationToken ct) =>
        Db.Providers.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);

    public Task<bool> IsProviderStaffAsync(long providerId, int userId, CancellationToken ct) =>
        Db.ProviderStaff.AnyAsync(s => s.ProviderId == providerId && s.UserId == userId, ct);

    // Adds the membership once, including when it is still pending in this unit of work.
    public async Task AddProviderStaffAsync(long providerId, int userId, CancellationToken ct)
    {
        if (Db.ProviderStaff.Local.Any(s => s.ProviderId == providerId && s.UserId == userId) ||
            await IsProviderStaffAsync(providerId, userId, ct))
            return;

        Db.ProviderStaff.Add(new ProviderStaff { ProviderId = providerId, UserId = userId });
    }

    public Task<bool> HasProviderAccessAsync(long providerId, int userId, int cooperativeId, string kind,
        bool requireActive, CancellationToken ct) =>
        (from provider in Db.Providers
         join staff in Db.ProviderStaff on provider.Id equals staff.ProviderId
         where provider.Id == providerId && provider.CooperativeId == cooperativeId &&
             provider.Kind == kind && (!requireActive || provider.IsActive) && staff.UserId == userId
         select provider.Id).AnyAsync(ct);

    public Task<Vehicle?> FindVehicleAsync(long id, CancellationToken ct) =>
        Db.Vehicles.AsNoTracking().SingleOrDefaultAsync(v => v.Id == id, ct);

    public Task<Provider> GetVehicleProviderAsync(long vehicleId, CancellationToken ct) =>
        (from vehicle in Db.Vehicles
         join provider in Db.Providers on vehicle.ProviderId equals provider.Id
         where vehicle.Id == vehicleId
         select provider).AsNoTracking().SingleAsync(ct);

    public Task<Trip?> FindTripAsync(long id, CancellationToken ct) =>
        Db.Trips.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct);

    public Task<long?> FindTripProviderIdAsync(long tripId, CancellationToken ct) =>
        (from trip in Db.Trips
         join vehicle in Db.Vehicles on trip.VehicleId equals vehicle.Id
         where trip.Id == tripId
         select (long?)vehicle.ProviderId).SingleOrDefaultAsync(ct);

    public Task<bool> IsTripCoordinatorAsync(long tripId, int userId, int cooperativeId, CancellationToken ct) =>
        (from trip in Db.Trips
         join vehicle in Db.Vehicles on trip.VehicleId equals vehicle.Id
         join provider in Db.Providers on vehicle.ProviderId equals provider.Id
         where trip.Id == tripId && trip.CoordinatorId == userId && provider.CooperativeId == cooperativeId
         select trip.Id).AnyAsync(ct);

    public Task<StorageBay?> FindBayAsync(long id, CancellationToken ct) =>
        Db.StorageBays.AsNoTracking().SingleOrDefaultAsync(b => b.Id == id, ct);

    private IQueryable<int> ActiveUsers(int cooperativeId, string role) =>
        from user in Db.Users
        join membership in Db.UserRoles on user.Id equals membership.UserId
        join identityRole in Db.Roles on membership.RoleId equals identityRole.Id
        where user.IsActive && user.CooperativeId == cooperativeId && identityRole.Name == role
        select user.Id;
}
