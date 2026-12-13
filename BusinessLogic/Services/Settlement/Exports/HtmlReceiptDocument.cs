using System.Globalization;
using System.Net;
using System.Text;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Services.Settlement.Exports;

internal sealed class HtmlReceiptDocument : IReceiptDocument
{
    public string ContentType => "text/html; charset=utf-8";

    public string? DownloadName(Receipt receipt) => null;

    public byte[] Render(Receipt receipt)
    {
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.Append($"<title>Receipt {Id(receipt.Id)}</title>");
        html.Append("<style>body{font-family:Arial,sans-serif;margin:24px}" +
                    "table{border-collapse:collapse;width:100%;margin-top:12px}" +
                    "th,td{border:1px solid #999;padding:6px;text-align:right}" +
                    "th:nth-child(2),td:nth-child(2),td.note,.totals th{text-align:left}</style>");
        html.Append("</head><body>");
        html.Append($"<h1>HarvestBridge Receipt #{Id(receipt.Id)}</h1>");
        html.Append($"<p>Order {Id(receipt.OrderId)} &middot; Issued {Time(receipt.IssuedAtUtc)}</p>");

        html.Append("<table><thead><tr>");
        foreach (var label in new[]
                 {
                     "Line", "Farm", "Dispatched kg", "Delivered kg", "Accepted kg", "Rejected kg", "Short kg",
                     "Price/kg (BDT)", "Accepted value (BDT)", "Freight (BDT)", "Storage (BDT)", "Advance paid (BDT)"
                 })
            html.Append($"<th scope=\"col\">{label}</th>");
        html.Append("</tr></thead><tbody>");

        foreach (var line in receipt.Lines.OrderBy(line => line.OrderLineId))
        {
            html.Append("<tr>");
            html.Append($"<td>{Id(line.OrderLineId)}</td>");
            html.Append($"<td>{WebUtility.HtmlEncode(line.FarmLabel)}</td>");
            html.Append($"<td>{Kg(line.DispatchedG)}</td>");
            html.Append($"<td>{Kg(line.DeliveredG)}</td>");
            html.Append($"<td>{Kg(line.AcceptedG)}</td>");
            html.Append($"<td>{Kg(line.DeliveredG - line.AcceptedG)}</td>");
            html.Append($"<td>{Kg(line.DispatchedG - line.DeliveredG)}</td>");
            html.Append($"<td>{Money(line.PricePerKg)}</td>");
            html.Append($"<td>{Money(line.AcceptedValue)}</td>");
            html.Append($"<td>{Money(line.FreightShare)}</td>");
            html.Append($"<td>{Money(line.StorageShare)}</td>");
            html.Append($"<td>{Money(line.AdvancePaidAtIssue)}</td>");
            html.Append("</tr>");

            if (!string.IsNullOrEmpty(line.DiscrepancyNote))
                html.Append($"<tr><th scope=\"row\">Note</th><td class=\"note\" colspan=\"11\">{WebUtility.HtmlEncode(line.DiscrepancyNote)}</td></tr>");
        }
        html.Append("</tbody></table>");

        html.Append("<table class=\"totals\"><tbody>");
        Row(html, "Produce total (BDT)", receipt.ProduceTotal);
        Row(html, "Freight total (BDT)", receipt.FreightTotal);
        Row(html, "Storage total (BDT)", receipt.StorageTotal);
        Row(html, "Invoice total (BDT)", receipt.InvoiceTotal);
        Row(html, "Paid at issue (BDT)", receipt.NetPaidAtIssue);
        Row(html, "Due at issue (BDT)", receipt.DueAtIssue);
        Row(html, "Credit at issue (BDT)", receipt.CreditAtIssue);
        html.Append("</tbody></table>");
        html.Append("<p><small>These figures were recorded when the receipt was issued.</small></p>");
        html.Append("</body></html>");

        return Encoding.UTF8.GetBytes(html.ToString());
    }

    private static void Row(StringBuilder html, string label, decimal value) =>
        html.Append($"<tr><th scope=\"row\">{label}</th><td>{Money(value)}</td></tr>");

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Kg(long grams) => (grams / 1000m).ToString("0.###", CultureInfo.InvariantCulture);

    private static string Time(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
}
