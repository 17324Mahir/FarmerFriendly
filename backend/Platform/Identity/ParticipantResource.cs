using Microsoft.AspNetCore.Authorization;

namespace HarvestBridge.Api.Platform.Identity;

// These facts come from the owning module's resource queries. A missing staff row is null.
public sealed record ProviderStaffFacts(int CooperativeId, long ProviderId, int UserId);
public sealed record TrackingTripFacts(int CooperativeId, long TripId, long ProviderId, int CoordinatorId,
    int? DriverId, int DriverAssignmentRevision, string State);
public sealed record SharingSessionFacts(long TripId, int DriverId, int DriverAssignmentRevision, DateTime? EndedAtUtc);

public sealed class ParticipantResource
{
    private readonly int cooperativeId;
    private readonly int? userId;
    private readonly string role;

    private ParticipantResource(int cooperativeId, int? userId, string role)
    {
        this.cooperativeId = cooperativeId;
        this.userId = userId;
        this.role = role;
    }

    public bool Allows(CurrentActor? actor) =>
        actor is not null && userId is > 0 && cooperativeId > 0 &&
        actor.CooperativeId == cooperativeId && actor.UserId == userId && actor.Role == role;

    public static ParticipantResource Farmer(int cooperativeId, int farmerId) =>
        new(cooperativeId, farmerId, ParticipantRoles.Farmer);
    public static ParticipantResource Buyer(int cooperativeId, int buyerId) =>
        new(cooperativeId, buyerId, ParticipantRoles.Buyer);
    public static ParticipantResource Coordinator(int cooperativeId, int? assignedCoordinatorId) =>
        new(cooperativeId, assignedCoordinatorId, ParticipantRoles.Coordinator);

    public static ParticipantResource TransportOperator(int cooperativeId, long tripProviderId, ProviderStaffFacts? staff) =>
        new(cooperativeId, MemberId(cooperativeId, tripProviderId, staff), ParticipantRoles.TransportOperator);
    public static ParticipantResource StorageOperator(int cooperativeId, long bayProviderId, ProviderStaffFacts? staff) =>
        new(cooperativeId, MemberId(cooperativeId, bayProviderId, staff), ParticipantRoles.StorageOperator);

    public static ParticipantResource StartDriverSharing(TrackingTripFacts trip, ProviderStaffFacts? staff)
    {
        var assignedMember = MemberId(trip.CooperativeId, trip.ProviderId, staff);
        var driver = trip.State == "Dispatched" && trip.DriverId == assignedMember ? trip.DriverId : null;
        return new(trip.CooperativeId, driver, ParticipantRoles.Driver);
    }

    public static ParticipantResource SubmitDriverFix(TrackingTripFacts trip, ProviderStaffFacts? staff, SharingSessionFacts? session) =>
        IsCurrentSession(trip, session) ? StartDriverSharing(trip, staff) : new(trip.CooperativeId, null, ParticipantRoles.Driver);

    public static ParticipantResource ReadLiveLocation(TrackingTripFacts trip, SharingSessionFacts? session) =>
        Coordinator(trip.CooperativeId, IsCurrentSession(trip, session) ? trip.CoordinatorId : null);

    private static int? MemberId(int cooperativeId, long providerId, ProviderStaffFacts? staff) =>
        staff is not null && staff.CooperativeId == cooperativeId && staff.ProviderId == providerId ? staff.UserId : null;

    private static bool IsCurrentSession(TrackingTripFacts trip, SharingSessionFacts? session) =>
        trip.State == "Dispatched" && session is not null && session.EndedAtUtc is null &&
        session.TripId == trip.TripId && session.DriverId == trip.DriverId &&
        session.DriverAssignmentRevision == trip.DriverAssignmentRevision;
}

public static class ParticipantResourcePolicy
{
    public const string Name = "ParticipantResource";

    public static IServiceCollection AddParticipantResourceAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(options => options.AddPolicy(Name, policy => policy.RequireAuthenticatedUser()
            .RequireAssertion(context => context.Resource is ParticipantResource resource &&
                resource.Allows(CurrentActor.From(context.User)))));
        return services;
    }
}
