using HarvestBridge.Domain.Models;

namespace HarvestBridge.Infrastructure.Exporters
{
    // Creator: the shared export steps. Subclasses decide which document to create.
    public abstract class AcceptanceExportCreator
    {
        public abstract string Format { get; }          // "html" or "csv"

        // Factory method
        protected abstract IReceiptDocument CreateDocument();

        // Same steps for every format.
        public ExportFile Export(Receipt receipt)
        {
            var document = CreateDocument();
            var content = document.Render(receipt);
            var fileName = $"receipt-{receipt.Id}-order-{receipt.OrderId}.{document.FileExtension}";

            return new ExportFile(content, document.ContentType, fileName, document.AsAttachment);
        }
    }

    // Concrete creator for HTML
    public class HtmlExportCreator : AcceptanceExportCreator
    {
        public override string Format => "html";
        protected override IReceiptDocument CreateDocument() => new HtmlReceiptDocument();
    }

    // Concrete creator for CSV
    public class CsvExportCreator : AcceptanceExportCreator
    {
        public override string Format => "csv";
        protected override IReceiptDocument CreateDocument() => new CsvReceiptDocument();
    }
}