using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Mappers;

public static class LogisticsMapper
{
    public static ProviderSummaryResponse ToProvider(Provider provider) =>
        new(provider.Id, provider.Name, provider.Kind);

    public static DriverOptionResponse ToDriverOption(DriverReadModel driver) =>
        new(driver.Id, driver.DisplayName);

    public static VehicleResponse ToVehicle(Vehicle vehicle) =>
        new(vehicle.Id, vehicle.ProviderId, vehicle.Registration, vehicle.RatedGrossG, vehicle.RatedCrates);

    public static VehicleCreatedResponse ToVehicleCreated(Vehicle vehicle, string etag) =>
        new(vehicle.Id, vehicle.ProviderId, vehicle.Registration, vehicle.RatedGrossG,
            vehicle.RatedCrates, etag);

    public static StorageProfileResponse ToStorageProfile(
        StorageProfile profile, IReadOnlyList<string> checklist) =>
        new(profile.Id, profile.ProviderId, profile.CropId, profile.ProfileCode,
            profile.Revision, profile.FactoryKind, checklist);

    public static StorageProfileCreatedResponse ToStorageProfileCreated(
        StorageProfile profile, IReadOnlyList<string> checklist) =>
        new(profile.Id, profile.ProviderId, profile.CropId, profile.ProfileCode,
            profile.Revision, profile.FactoryKind, checklist);

    public static TripView ToTripView(Trip trip, string etag, IReadOnlyList<long>? planIds = null) =>
        new(trip.Id, trip.VehicleId, trip.CoordinatorId, trip.DriverId,
            trip.DriverAssignmentRevision, trip.Destination, trip.PickupFromUtc,
            trip.PickupToUtc, trip.DeliverFromUtc, trip.DeliverToUtc, trip.MaxGrossG,
            trip.MaxCrates, trip.MaxGrossG - trip.UsedGrossG, trip.MaxCrates - trip.UsedCrates,
            trip.FareBudgetBdt, trip.CommittedFareBdt, trip.Status, etag, planIds ?? []);

    public static StorageBayView ToStorageBayView(
        StorageBay bay, string etag, IReadOnlyList<BayDayView>? days = null) =>
        new(bay.Id, bay.ProviderId, bay.Code, bay.Location, bay.IsActive, etag, days ?? []);

    public static BayDayView ToBayDayView(BayDay day, StorageProfile profile, string etag) =>
        new(day.Id, day.LocalDate, day.ProfileId, profile.ProfileCode, day.MaxGrossG,
            day.MaxCrates, day.MaxGrossG - day.UsedGrossG, day.MaxCrates - day.UsedCrates, etag);

    public static HandlingLineView ToHandlingLine(
        long orderLineId, string pickupPoint, long netG, long grossG, int crates,
        string state, bool canReturn, long? profileId, string? profileCode,
        IReadOnlyList<string> checklist, DateOnly? storageFrom, DateOnly? storageUntil) =>
        new(orderLineId, pickupPoint, netG, grossG, crates, state, canReturn,
            profileId, profileCode, checklist, storageFrom, storageUntil);

    public static FareRequestView ToFareRequest(
        long planId, string state, int round, int revision, long? fareOfferId,
        decimal? amountBdt, string destination, DateTime pickupFromUtc, DateTime pickupToUtc,
        DateTime? requestedDeliveryFromUtc, DateTime? requestedDeliveryToUtc,
        long requestedNetG, long? quotedGrossG, int? quotedCrates) =>
        new(planId, state, round, revision, fareOfferId, amountBdt, destination,
            pickupFromUtc, pickupToUtc, requestedDeliveryFromUtc, requestedDeliveryToUtc,
            requestedNetG, quotedGrossG, quotedCrates);

    public static FareOfferCreatedResponse ToFareOfferCreated(FareOffer offer) =>
        new(offer.Id, offer.TripId, offer.PlanId, offer.Revision, offer.AmountBdt, offer.ApprovedAtUtc);

    public static TripTransitionResponse ToTripTransition(
        Trip trip, DateTime? atUtc, IReadOnlyList<long> planIds, string etag) =>
        new(trip.Id, trip.Status, atUtc, planIds, etag);

    public static HandlingEventResponse ToHandlingEvent(HandlingEvent handlingEvent) =>
        new(handlingEvent.Id, handlingEvent.OrderLineId, handlingEvent.Kind, handlingEvent.AtUtc);
}
