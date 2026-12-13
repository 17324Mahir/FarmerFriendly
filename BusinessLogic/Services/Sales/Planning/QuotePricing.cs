using HarvestBridge.BLL.DTOs.Sales;
using System.Numerics;

namespace HarvestBridge.BLL.Services.Sales.Planning;

internal static class QuotePricing
{
    internal static Dictionary<(long Request, long Lot), decimal> SplitFare(decimal amount, QuoteMemberInput[] requests)
    {
        if (amount < 0m || amount > PlanningInput.MaxBdt || decimal.Round(amount, 2) != amount)
            throw new SalesError(409, "invalid_fare", "The approved fare is outside the supported range.");

        var lines = requests.SelectMany(r => r.Lines.Select(l => (r.RequestId, l.LotId, l.NetG))).ToArray();
        var totalG = lines.Aggregate(BigInteger.Zero, (sum, line) => sum + line.NetG);
        var cents = new BigInteger(amount * 100m);
        var shares = lines.Select(line =>
        {
            var share = BigInteger.DivRem(cents * line.NetG, totalG, out var remainder);
            return (line.RequestId, line.LotId, share, remainder);
        }).OrderByDescending(line => line.remainder).ThenBy(line => line.RequestId).ThenBy(line => line.LotId).ToArray();

        var remaining = (int)(cents - shares.Aggregate(BigInteger.Zero, (sum, line) => sum + line.share));
        var result = new Dictionary<(long, long), decimal>();
        for (var index = 0; index < shares.Length; index++)
        {
            var line = shares[index];
            result[(line.RequestId, line.LotId)] = (decimal)(line.share + (index < remaining ? 1 : 0)) / 100m;
        }
        return result;
    }

    internal static (decimal Produce, decimal Advance) PriceLine(LotFacts lot, long grams, decimal freight)
    {
        if (lot.PricePerKgBdt < 0 || lot.PricePerKgBdt > PlanningInput.MaxBdt ||
            decimal.Round(lot.PricePerKgBdt, 2) != lot.PricePerKgBdt)
            throw new SalesError(409, "invalid_offer", "The lot has an invalid price.");
        // Net grams and DECIMAL(19,2) prices can overflow decimal before the division by 1,000.
        var produceCents = (new BigInteger(lot.PricePerKgBdt * 100m) * grams + 500) / 1000;
        if (produceCents > new BigInteger(PlanningInput.MaxBdt * 100m))
            throw PlanningInput.Invalid("Quoted produce value exceeds the supported range.");
        var produce = (decimal)produceCents / 100m;
        var advance = (lot.TermCode, lot.ProduceAdvancePct) switch
        {
            ("CashOnDelivery", null) => 0m,
            ("FreightOnlyAdvance", null) => freight,
            ("ProduceAdvance", decimal pct) when pct > 0m && pct <= 100m && decimal.Round(pct, 2) == pct
                => decimal.Round(produce * pct / 100m, 2, MidpointRounding.AwayFromZero),
            _ => throw new SalesError(409, "invalid_offer", "The lot has invalid payment terms.")
        };
        return (produce, advance);
    }
}
