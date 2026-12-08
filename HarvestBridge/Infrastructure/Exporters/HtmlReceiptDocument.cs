using System.Globalization;
using System.Net;
using System.Text;
using HarvestBridge.Domain.Models;

namespace HarvestBridge.Infrastructure.Exporters
{
    // Concrete product: UTF-8 HTML receipt.
    public class HtmlReceiptDocument : IReceiptDocument
    {
        public string ContentType => "text/html; charset=utf-8";
        public string FileExtension => "html";
        public bool AsAttachment => false;

        public byte[] Render(Receipt r)
        {
            var sb = new StringBuilder();

            sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
            sb.Append($"<title>Receipt {E(r.Id.ToString())}</title>");
            sb.Append("<style>body{font-family:Arial,sans-serif;margin:24px}" +
                      "table{border-collapse:collapse;width:100%;margin-top:12px}" +
                      "th,td{border:1px solid #999;padding:6px;text-align:right}" +
                      "th:nth-child(2),td:nth-child(2),td.note{text-align:left}" +
                      ".totals td:first-child{text-align:left;font-weight:bold}</style>");
            sb.Append("</head><body>");

            sb.Append($"<h1>HarvestBridge Receipt #{E(r.Id.ToString())}</h1>");
            sb.Append($"<p>Order {E(r.OrderId.ToString())} &middot; Issued {E(Time(r.IssuedAtUtc))}</p>");

            // Line table
            sb.Append("<table><tr><th>Line</th><th>Farm</th><th>Dispatched kg</th><th>Delivered kg</th>" +
                      "<th>Accepted kg</th><th>Rejected kg</th><th>Short kg</th><th>Price/kg</th>" +
                      "<th>Accepted value</th><th>Freight</th><th>Storage</th><th>Advance paid</th></tr>");

            foreach (var l in r.Lines.OrderBy(x => x.OrderLineId))
            {
                sb.Append("<tr>");
                sb.Append($"<td>{E(l.OrderLineId.ToString())}</td>");
                sb.Append($"<td>{E(l.FarmLabel)}</td>");
                sb.Append($"<td>{Kg(l.DispatchedG)}</td>");
                sb.Append($"<td>{Kg(l.DeliveredG)}</td>");
                sb.Append($"<td>{Kg(l.AcceptedG)}</td>");
                sb.Append($"<td>{Kg(l.DeliveredG - l.AcceptedG)}</td>");
                sb.Append($"<td>{Kg(l.DispatchedG - l.DeliveredG)}</td>");
                sb.Append($"<td>{M(l.PricePerKg)}</td>");
                sb.Append($"<td>{M(l.AcceptedValue)}</td>");
                sb.Append($"<td>{M(l.FreightShare)}</td>");
                sb.Append($"<td>{M(l.StorageShare)}</td>");
                sb.Append($"<td>{M(l.AdvancePaidAtIssue)}</td>");
                sb.Append("</tr>");

                if (!string.IsNullOrEmpty(l.DiscrepancyNote))
                    sb.Append($"<tr><td></td><td class=\"note\" colspan=\"11\">Note: {E(l.DiscrepancyNote)}</td></tr>");
            }
            sb.Append("</table>");

            // Totals
            sb.Append("<table class=\"totals\">");
            Row(sb, "Produce total (BDT)", r.ProduceTotal);
            Row(sb, "Freight total (BDT)", r.FreightTotal);
            Row(sb, "Storage total (BDT)", r.StorageTotal);
            Row(sb, "Invoice total (BDT)", r.InvoiceTotal);
            Row(sb, "Paid at issue (BDT)", r.NetPaidAtIssue);
            Row(sb, "Due at issue (BDT)", r.DueAtIssue);
            Row(sb, "Credit at issue (BDT)", r.CreditAtIssue);
            sb.Append("</table>");

            sb.Append("<p><small>Figures are frozen at issue. Later payments change the live balance, not this receipt.</small></p>");
            sb.Append("</body></html>");

            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        private static void Row(StringBuilder sb, string label, decimal value) =>
            sb.Append($"<tr><td>{E(label)}</td><td>{M(value)}</td></tr>");

        // HTML-escape every value so text like <script> is shown, not run.
        private static string E(string value) => WebUtility.HtmlEncode(value);

        private static string M(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Kg(long grams) => (grams / 1000m).ToString("0.###", CultureInfo.InvariantCulture);

        private static string Time(DateTime utc) =>
            DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
    }
}