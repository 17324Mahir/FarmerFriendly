using HarvestBridge.Domain.Models;

namespace HarvestBridge.Infrastructure.Exporters
{
    // Product: one export document format.
    public interface IReceiptDocument
    {
        string ContentType { get; }
        string FileExtension { get; }
        bool AsAttachment { get; }          // true = download, false = show in browser
        byte[] Render(Receipt receipt);
    }

    // Finished export ready to send.
    public record ExportFile(byte[] Content, string ContentType, string FileName, bool AsAttachment);
}