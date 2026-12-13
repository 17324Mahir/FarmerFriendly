using System.Numerics;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Settlement;

internal static class ReceiptPricing
{
    internal const decimal MaxBdt = 99999999999999999.99m;

    internal static decimal AcceptedProduce(long acceptedG, decimal pricePerKg)
    {
        if (acceptedG < 0 || !IsMoney(pricePerKg))
            throw InvalidMoney();

        // Calculate in whole cents so the gram multiplication stays exact before rounding.
        var cents = (new BigInteger(pricePerKg * 100m) * acceptedG + 500) / 1000;
        if (cents > new BigInteger(MaxBdt * 100m))
            throw InvalidMoney();

        return (decimal)cents / 100m;
    }

    internal static void ValidateQuantities(long dispatchedG, long deliveredG, long acceptedG, string? discrepancyNote)
    {
        if (acceptedG < 0 || acceptedG > deliveredG || deliveredG > dispatchedG)
            throw new CommandException(400, "quantities_invalid",
                "Accepted grams cannot exceed delivered grams, and delivered grams cannot exceed dispatched grams. Gram counts must be nonnegative.");

        if ((deliveredG < dispatchedG || acceptedG < deliveredG) && string.IsNullOrWhiteSpace(discrepancyNote))
            throw new CommandException(400, "note_required", "Explain any shortfall or rejection on the source line.");
    }

    internal static void ApplyTotals(Receipt receipt, decimal netPaid)
    {
        var produce = receipt.Lines.Sum(line => line.AcceptedValue);
        var freight = receipt.Lines.Sum(line => line.FreightShare);
        var storage = receipt.Lines.Sum(line => line.StorageShare);
        var invoice = produce + freight + storage;
        if (!IsMoney(produce) || !IsMoney(freight) || !IsMoney(storage) || !IsMoney(invoice) || !IsMoney(netPaid))
            throw InvalidMoney();

        receipt.ProduceTotal = produce;
        receipt.FreightTotal = freight;
        receipt.StorageTotal = storage;
        receipt.InvoiceTotal = invoice;
        receipt.NetPaidAtIssue = netPaid;
        receipt.DueAtIssue = Math.Max(invoice - netPaid, 0m);
        receipt.CreditAtIssue = Math.Max(netPaid - invoice, 0m);
    }

    private static bool IsMoney(decimal amount) =>
        amount is >= 0m and <= MaxBdt && decimal.Round(amount, 2) == amount;

    private static CommandException InvalidMoney() =>
        new(409, "receipt_value_out_of_range", "The receipt amount is outside the supported BDT range.");
}
