using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Services.Settlement.Exports;

internal static class ReceiptExport
{
    private static readonly Dictionary<string, AcceptanceExportCreator> Creators = new(StringComparer.OrdinalIgnoreCase)
    {
        ["html"] = new HtmlExportCreator(),
        ["csv"] = new CsvExportCreator()
    };

    internal static ExportFile? Render(string format, Receipt receipt) =>
        Creators.TryGetValue(format, out var creator) ? creator.Export(receipt) : null;
}

public sealed record ExportFile(byte[] Content, string ContentType, string? DownloadName);

internal interface IReceiptDocument
{
    string ContentType { get; }
    string? DownloadName(Receipt receipt);
    byte[] Render(Receipt receipt);
}

internal abstract class AcceptanceExportCreator
{
    protected abstract IReceiptDocument CreateDocument();

    internal ExportFile Export(Receipt receipt)
    {
        var document = CreateDocument();
        return new ExportFile(document.Render(receipt), document.ContentType, document.DownloadName(receipt));
    }
}

internal sealed class HtmlExportCreator : AcceptanceExportCreator
{
    protected override IReceiptDocument CreateDocument() => new HtmlReceiptDocument();
}

internal sealed class CsvExportCreator : AcceptanceExportCreator
{
    protected override IReceiptDocument CreateDocument() => new CsvReceiptDocument();
}
