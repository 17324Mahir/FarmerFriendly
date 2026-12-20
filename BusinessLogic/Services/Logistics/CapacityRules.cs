
using System.Globalization;
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public static class CapacityRules
{
    public static void Limits(long grams, int crates)
    {
        if (grams <= 0 || crates <= 0)
            throw Invalid("Gross capacity and crate positions must both be positive.");
    }

    public static decimal Money(decimal amount)
    {
        if (amount < 0 ||
            amount > 99999999999999999.99m ||
            decimal.Round(amount, 2) != amount)
        {
            throw Invalid("Supply a nonnegative BDT amount with at most two decimal places.");
        }

        return amount;
    }

    public static TripInput Normalize(TripInput input)
    {
        MarketplaceHttp.Positive(input.VehicleId, "vehicle ID");
        Limits(input.MaxGrossG, input.MaxCrates);
        Money(input.FareBudgetBdt);

        if (input.DriverId is <= 0)
            throw Invalid("Supply a positive driver ID or omit it.");

        var value = input with
        {
            Destination = MarketplaceHttp.RequiredText(
                input.Destination, 240, "Destination"),

            PickupFromUtc = MarketplaceHttp.NormalizeUtc(
                input.PickupFromUtc, "pickup start"),

            PickupToUtc = MarketplaceHttp.NormalizeUtc(
                input.PickupToUtc, "pickup end"),

            DeliverFromUtc = MarketplaceHttp.NormalizeUtc(
                input.DeliverFromUtc, "delivery start"),

            DeliverToUtc = MarketplaceHttp.NormalizeUtc(
                input.DeliverToUtc, "delivery end")
        };

        if (value.PickupFromUtc >= value.PickupToUtc ||
            value.DeliverFromUtc >= value.DeliverToUtc ||
            value.PickupFromUtc >= value.DeliverToUtc)
        {
            throw Invalid(
                "Use increasing pickup and delivery windows with pickup possible before delivery.");
        }

        return value;
    }

    public static DateOnly Date(string text, string field)
    {
        if (!DateOnly.TryParseExact(
            text,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date))
        {
            throw Invalid($"Use YYYY-MM-DD for {field}.");
        }

        return date;
    }

    public static DateTime Now(TimeProvider clock) =>
        MarketplaceHttp.NormalizeUtc(
            clock.GetUtcNow().UtcDateTime, "server time");

    public static CommandException Invalid(string message) =>
        new(400, "invalid_request", message);

    public static CommandException Conflict(
        string message,
        string code = "logistics_conflict") =>
        new(409, code, message);

    public static CommandException Missing(string message) =>
        new(404, "not_found", message);

    public static CommandException Forbidden() =>
        new(403, "forbidden", "Access denied.");
}
