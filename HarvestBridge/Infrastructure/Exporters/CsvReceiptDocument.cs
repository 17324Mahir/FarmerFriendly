using System.Globalization;
using System.Text;
using HarvestBridge.Domain.Models;

namespace HarvestBridge.Infrastructure.Exporters
{
    // Concrete product: downloadable UTF-8 CSV receipt.
    public class CsvReceiptDocument : IReceiptDocument
    {
        public string ContentType => "text/csv; charset=utf-8";
        public string FileExtension => "csv";
        public bool AsAttachment => true;

        public byte[] Render(Receipt r)
        {
            var rows = new List<string>
            {
                $"Receipt,{r.Id}",
                $"Order,{r.OrderId}",
                $"IssuedAtUtc,{DateTime.SpecifyKind(r.IssuedAtUtc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)}",
                "",
                "OrderLineId,FarmLabel,DispatchedG,DeliveredG,AcceptedG,RejectedG,ShortG,PricePerKg,AcceptedValue,FreightShare,StorageShare,AdvancePaidAtIssue,DiscrepancyNote"
            };

            foreach (var l in r.Lines.OrderBy(x => x.OrderLineId))
            {
                rows.Add(string.Join(",",
                    l.OrderLineId,
                    Text(l.FarmLabel),
                    l.DispatchedG,
                    l.DeliveredG,
                    l.AcceptedG,
                    l.DeliveredG - l.AcceptedG,
                    l.DispatchedG - l.DeliveredG,
                    M(l.PricePerKg),
                    M(l.AcceptedValue),
                    M(l.FreightShare),
                    M(l.StorageShare),
                    M(l.AdvancePaidAtIssue),
                    Text(l.DiscrepancyNote)));
            }

            rows.Add("");
            rows.Add($"ProduceTotal,{M(r.ProduceTotal)}");
            rows.Add($"FreightTotal,{M(r.FreightTotal)}");
            rows.Add($"StorageTotal,{M(r.StorageTotal)}");
            rows.Add($"InvoiceTotal,{M(r.InvoiceTotal)}");
            rows.Add($"NetPaidAtIssue,{M(r.NetPaidAtIssue)}");
            rows.Add($"DueAtIssue,{M(r.DueAtIssue)}");
            rows.Add($"CreditAtIssue,{M(r.CreditAtIssue)}");

            var csv = string.Join("\r\n", rows) + "\r\n";

            // UTF-8 with BOM so Excel opens non-English text correctly.
            return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        }

        // Free text: block spreadsheet formulas and quote the value.
        private static string Text(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return "";

            // A cell starting with = + - @ tab or CR could run as a formula in Excel.
            if ("=+-@\t\r".Contains(value[0]))
                value = "'" + value;

            // Wrap in quotes and double any quote inside.
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static string M(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    }
}