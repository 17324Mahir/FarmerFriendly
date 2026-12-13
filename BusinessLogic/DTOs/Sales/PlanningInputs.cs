using HarvestBridge.BLL.Services.Sales;

namespace HarvestBridge.BLL.DTOs.Sales;

public sealed record PlanInput(long TripId, long[] RequestIds)
{
    internal PlanInput Normalize()
    {
        PlanningInput.Positive(TripId);
        PlanningInput.Distinct(RequestIds, "Supply at least one distinct request ID.");
        return this with { RequestIds = RequestIds.Order().ToArray() };
    }
}

public sealed record QuoteRoundInput(long FareOfferId, QuoteMemberInput[] Requests)
{
    internal QuoteRoundInput Normalize()
    {
        PlanningInput.Positive(FareOfferId);
        var members = (Requests ?? []).Select(m => m?.Normalize() ?? throw PlanningInput.Invalid("A request is missing."))
            .OrderBy(m => m.RequestId).ToArray();
        PlanningInput.Distinct(members.Select(m => m.RequestId).ToArray(), "Supply each request exactly once.");
        return this with { Requests = members };
    }
}

public sealed record QuoteMemberInput(long RequestId, QuoteLineInput[] Lines)
{
    internal QuoteMemberInput Normalize()
    {
        var lines = (Lines ?? []).Select(l => l?.Normalize() ?? throw PlanningInput.Invalid("A source line is missing."))
            .OrderBy(l => l.LotId).ToArray();
        PlanningInput.Distinct(lines.Select(l => l.LotId).ToArray(), "Supply one line per source lot and request.");
        return this with { Lines = lines };
    }
}

public sealed record QuoteLineInput(long LotId, long NetG, long GrossG, int Crates, QuoteDayInput[] StorageDays)
{
    internal QuoteLineInput Normalize()
    {
        if (NetG <= 0 || GrossG < NetG || Crates <= 0)
            throw PlanningInput.Invalid("Net grams and crates must be positive, and gross grams must cover net grams.");
        var days = (StorageDays ?? []).OrderBy(d => d?.BayDayId).ToArray();
        if (days.Any(d => d is null || d.BayDayId <= 0 || d.FeeBdt < 0m || d.FeeBdt > PlanningInput.MaxBdt) ||
            days.Select(d => d.BayDayId).Distinct().Count() != days.Length)
            throw PlanningInput.Invalid("Supply a unique bay-day and a nonnegative fee for each storage date.");
        return this with { StorageDays = days };
    }
}

public sealed record QuoteDayInput(long BayDayId, [property: System.Text.Json.Serialization.JsonRequired] decimal FeeBdt);

internal static class PlanningInput
{
    internal const decimal MaxBdt = 99999999999999999.99m;
    internal static SalesError Invalid(string message) => new(400, "invalid_request", message);
    internal static void Positive(long id)
    {
        if (id <= 0) throw Invalid("A positive ID is required.");
    }
    internal static void Distinct(long[]? ids, string error)
    {
        if (ids is null || ids.Length == 0 || ids.Any(id => id <= 0) || ids.Distinct().Count() != ids.Length)
            throw Invalid(error);
    }
}
