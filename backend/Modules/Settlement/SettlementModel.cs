using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Platform.Identity;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HarvestBridge.Api.Modules.Settlement;

internal static class SettlementModel
{
    internal static void Configure(ModelBuilder model, bool sqlServer)
    {
        const string schema = "settlement";

        // The SQLite test provider stores decimals as text. Cast before applying numeric checks.
        string Money(string column) => sqlServer ? $"[{column}]" : $"CAST([{column}] AS NUMERIC)";
        string NonNegative(params string[] columns) => string.Join(" AND ", columns.Select(column => $"{Money(column)} >= 0"));
        string AmountAtScale(string expression) => sqlServer ? expression : $"ROUND({expression}, 2)";
        string HasText(string column) => $"[{column}] IS NOT NULL AND {(sqlServer ? "LEN" : "LENGTH")}(TRIM([{column}])) > 0";

        var payment = model.Entity<Payment>();
        payment.ToTable("Payments", schema, table =>
        {
            table.HasCheckConstraint("CK_Payments_Amount_Positive", $"{Money(nameof(Payment.Amount))} > 0");
            table.HasCheckConstraint("CK_Payments_Reference", HasText(nameof(Payment.Reference)));
            table.HasCheckConstraint("CK_Payments_Method", "[Method] IN ('Cash','Transfer')");
            table.HasCheckConstraint("CK_Payments_Kind_Line",
                "([Kind] = 'Advance' AND [OrderLineId] IS NOT NULL) OR " +
                "([Kind] IN ('Delivery','Refund') AND [OrderLineId] IS NULL)");
        });
        payment.HasOne<Cooperative>().WithMany().HasForeignKey(p => p.CooperativeId);
        payment.HasOne<SalesOrder>().WithMany().HasForeignKey(p => p.OrderId);
        payment.HasOne<OrderLine>().WithMany().HasForeignKey(p => new { p.OrderId, p.OrderLineId })
            .HasPrincipalKey(l => new { l.OrderId, l.Id });
        payment.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.RecordedBy);
        payment.Property(p => p.Kind).HasMaxLength(24).IsUnicode(false);
        payment.Property(p => p.Method).HasMaxLength(12).IsUnicode(false);
        var reference = payment.Property(p => p.Reference).HasMaxLength(100);
        if (sqlServer) reference.UseCollation("Latin1_General_100_BIN2");
        payment.HasIndex(p => new { p.CooperativeId, p.Reference }).IsUnique();
        var lookup = payment.HasIndex(p => new { p.OrderId, p.Kind, p.OrderLineId });
        if (sqlServer) lookup.IncludeProperties(p => p.Amount);

        var receipt = model.Entity<Receipt>();
        receipt.ToTable("Receipts", schema, table =>
        {
            var produce = Money(nameof(Receipt.ProduceTotal));
            var freight = Money(nameof(Receipt.FreightTotal));
            var storage = Money(nameof(Receipt.StorageTotal));
            var invoice = Money(nameof(Receipt.InvoiceTotal));
            var paid = Money(nameof(Receipt.NetPaidAtIssue));
            var due = Money(nameof(Receipt.DueAtIssue));
            var credit = Money(nameof(Receipt.CreditAtIssue));
            table.HasCheckConstraint("CK_Receipts_NonNegative", NonNegative(
                nameof(Receipt.ProduceTotal), nameof(Receipt.FreightTotal), nameof(Receipt.StorageTotal),
                nameof(Receipt.InvoiceTotal), nameof(Receipt.NetPaidAtIssue), nameof(Receipt.DueAtIssue),
                nameof(Receipt.CreditAtIssue)));
            table.HasCheckConstraint("CK_Receipts_Invoice", $"{invoice} = {AmountAtScale($"{produce} + {freight} + {storage}")}");
            table.HasCheckConstraint("CK_Receipts_Balance", $"{AmountAtScale($"{due} - {credit}")} = {AmountAtScale($"{invoice} - {paid}")}");
            table.HasCheckConstraint("CK_Receipts_DueOrCredit", $"{due} = 0 OR {credit} = 0");
        });
        receipt.HasOne<SalesOrder>().WithMany().HasForeignKey(r => r.OrderId);
        receipt.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.IssuedBy);
        receipt.HasIndex(r => r.OrderId).IsUnique();
        receipt.HasAlternateKey(r => new { r.OrderId, r.Id });

        var receiptLine = model.Entity<ReceiptLine>();
        receiptLine.ToTable("ReceiptLines", schema, table =>
        {
            table.HasCheckConstraint("CK_ReceiptLines_Quantities",
                "[AcceptedG] >= 0 AND [AcceptedG] <= [DeliveredG] AND [DeliveredG] <= [DispatchedG]");
            table.HasCheckConstraint("CK_ReceiptLines_Note",
                $"([DeliveredG] = [DispatchedG] AND [AcceptedG] = [DeliveredG]) OR ({HasText(nameof(ReceiptLine.DiscrepancyNote))})");
            table.HasCheckConstraint("CK_ReceiptLines_NonNegative", NonNegative(
                nameof(ReceiptLine.PricePerKg), nameof(ReceiptLine.AcceptedValue), nameof(ReceiptLine.FreightShare),
                nameof(ReceiptLine.StorageShare), nameof(ReceiptLine.AdvancePaidAtIssue)));
        });
        receiptLine.HasKey(l => new { l.ReceiptId, l.OrderLineId });
        receiptLine.HasOne(l => l.Receipt).WithMany(r => r.Lines).HasForeignKey(l => new { l.OrderId, l.ReceiptId })
            .HasPrincipalKey(r => new { r.OrderId, r.Id });
        receiptLine.HasOne<OrderLine>().WithMany().HasForeignKey(l => new { l.OrderId, l.OrderLineId })
            .HasPrincipalKey(l => new { l.OrderId, l.Id });
        receiptLine.HasIndex(l => l.OrderLineId).IsUnique();
        receiptLine.Property(l => l.FarmLabel).HasMaxLength(160);
        receiptLine.Property(l => l.DiscrepancyNote).HasMaxLength(500);

        var dispute = model.Entity<Dispute>();
        dispute.ToTable("Disputes", schema, table =>
        {
            table.HasCheckConstraint("CK_Disputes_Reason", HasText(nameof(Dispute.Reason)));
            table.HasCheckConstraint("CK_Disputes_Resolution",
                "([Status] = 'Open' AND [Resolution] IS NULL AND [ResolvedBy] IS NULL AND [ResolvedAtUtc] IS NULL) OR " +
                $"([Status] = 'Resolved' AND {HasText(nameof(Dispute.Resolution))} AND [ResolvedBy] IS NOT NULL AND [ResolvedAtUtc] IS NOT NULL)");
        });
        dispute.HasOne(d => d.ReceiptLine).WithMany(l => l.Disputes).HasForeignKey(d => new { d.ReceiptId, d.OrderLineId });
        dispute.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.OpenedBy);
        dispute.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.ResolvedBy);
        dispute.HasIndex(d => new { d.ReceiptId, d.OrderLineId }).IsUnique().HasFilter("[Status] = 'Open'");
        dispute.HasIndex(d => new { d.Status, d.OpenedAtUtc, d.Id });
        dispute.Property(d => d.Status).HasMaxLength(12).IsUnicode(false);
        dispute.Property(d => d.Reason).HasMaxLength(500);
        dispute.Property(d => d.Resolution).HasMaxLength(500);
        if (sqlServer) dispute.Property(d => d.Version).IsRowVersion();
        else dispute.Property(d => d.Version).IsConcurrencyToken().ValueGeneratedNever();

        var cancellation = model.Entity<Cancellation>();
        cancellation.ToTable("Cancellations", schema, table =>
        {
            table.HasCheckConstraint("CK_Cancellations_Refundable", NonNegative(nameof(Cancellation.RefundableAtCancellation)));
            table.HasCheckConstraint("CK_Cancellations_Reason", HasText(nameof(Cancellation.Reason)));
        });
        cancellation.HasKey(c => c.OrderId);
        cancellation.Property(c => c.OrderId).ValueGeneratedNever();
        cancellation.HasOne<SalesOrder>().WithOne().HasForeignKey<Cancellation>(c => c.OrderId);
        cancellation.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.RecordedBy);
        cancellation.Property(c => c.Reason).HasMaxLength(500);

        var utc = new ValueConverter<DateTime, DateTime>(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        foreach (var entity in model.Model.GetEntityTypes().Where(e => e.GetSchema() == schema))
        {
            foreach (var key in entity.GetForeignKeys()) key.DeleteBehavior = DeleteBehavior.NoAction;
            foreach (var property in entity.GetProperties())
            {
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (type == typeof(decimal))
                {
                    property.SetPrecision(19);
                    property.SetScale(2);
                }
                if (type == typeof(DateTime))
                {
                    property.SetPrecision(3);
                    property.SetValueConverter(utc);
                }
            }
        }
    }
}
