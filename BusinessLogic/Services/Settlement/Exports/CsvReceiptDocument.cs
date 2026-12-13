using System.Globalization;
using System.Text;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Services.Settlement.Exports;

internal sealed class CsvReceiptDocument : IReceiptDocument
{
    public string ContentType => "text/csv; charset=utf-8";

    public string DownloadName(Receipt receipt) => $"receipt-{Id(receipt.Id)}-order-{Id(receipt.OrderId)}.csv";

    public byte[] Render(Receipt receipt)
    {
        var rows = new List<string>
        {
            $"Receipt,{Id(receipt.Id)}",
            $"Order,{Id(receipt.OrderId)}",
            $"IssuedAtUtc,{receipt.IssuedAtUtc.ToString("yyyy-MM-ddTHH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)}",
            "",
            "OrderLineId,FarmLabel,DispatchedG,DeliveredG,AcceptedG,RejectedG,ShortG,PricePerKg,AcceptedValue,FreightShare,StorageShare,AdvancePaidAtIssue,DiscrepancyNote"
        };

        foreach (var line in receipt.Lines.OrderBy(line => line.OrderLineId))
        {
            rows.Add(string.Join(",",
                Id(line.OrderLineId),
                Text(line.FarmLabel),
                Id(line.DispatchedG),
                Id(line.DeliveredG),
                Id(line.AcceptedG),
                Id(line.DeliveredG - line.AcceptedG),
                Id(line.DispatchedG - line.DeliveredG),
                Money(line.PricePerKg),
                Money(line.AcceptedValue),
                Money(line.FreightShare),
                Money(line.StorageShare),
                Money(line.AdvancePaidAtIssue),
                Text(line.DiscrepancyNote)));
        }

        rows.Add("");
        rows.Add($"ProduceTotal,{Money(receipt.ProduceTotal)}");
        rows.Add($"FreightTotal,{Money(receipt.FreightTotal)}");
        rows.Add($"StorageTotal,{Money(receipt.StorageTotal)}");
        rows.Add($"InvoiceTotal,{Money(receipt.InvoiceTotal)}");
        rows.Add($"NetPaidAtIssue,{Money(receipt.NetPaidAtIssue)}");
        rows.Add($"DueAtIssue,{Money(receipt.DueAtIssue)}");
        rows.Add($"CreditAtIssue,{Money(receipt.CreditAtIssue)}");

        var csv = string.Join("\r\n", rows) + "\r\n";
        // The UTF-8 byte order mark helps spreadsheet apps detect Bengali and other text.
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
    }

    private static string Text(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        // Preserve free text while preventing spreadsheet formula interpretation.
        var firstVisible = value.FirstOrDefault(c => !char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format);
        if (value[0] is '\t' or '\r' or '\n' || firstVisible is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠')
            value = "'" + value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
