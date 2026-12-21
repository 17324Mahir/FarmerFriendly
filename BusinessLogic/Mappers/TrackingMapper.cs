using HarvestBridge.BLL.DTOs.Tracking;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Mappers;

public static class TrackingMapper
{
    public static DriverTripDto ToDriverTrip(
        long tripId,
        string destination,
        string status,
        DateTime deliverFromUtc,
        long? sessionId) =>
        new()
        {
            TripId = tripId,
            Destination = destination,
            Status = status,
            DeliverFromUtc = deliverFromUtc,
            SessionId = sessionId
        };

    public static TrackingSessionDto ToSession(TrackingSession session) =>
        new()
        {
            SessionId = session.Id,
            TripId = session.TripId,
            StartedAtUtc = session.StartedAtUtc,
            EndedAtUtc = session.EndedAtUtc,
            EndReason = session.EndReason
        };

    public static TrackingFixResultDto ToFixResult(TrackingSample sample) =>
        new()
        {
            SessionId = sample.SessionId,
            SampleId = sample.SampleId,
            ReceivedAtUtc = sample.ReceivedAtUtc
        };

    public static TrackingPositionDto ToPosition(TrackingSample fix, DateTime now)
    {
        var age = (int)Math.Min(
            int.MaxValue,
            Math.Max(0, Math.Floor((now - fix.CapturedAtUtc).TotalSeconds)));

        return new TrackingPositionDto
        {
            SessionId = fix.SessionId,
            CapturedAtUtc = fix.CapturedAtUtc,
            ReceivedAtUtc = fix.ReceivedAtUtc,
            Latitude = (double)fix.Latitude,
            Longitude = (double)fix.Longitude,
            AccuracyM = (double)fix.AccuracyM,
            AgeSeconds = age,
            Stale = age >= 60
        };
    }

    public static TrackingAvailabilityDto Unavailable() => new(false);
}
