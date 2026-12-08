using HarvestBridge.Domain.Models;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Infrastructure.EF
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<Payment> Payments { get; set; }

        public DbSet<Receipt> Receipts { get; set; }

        public DbSet<ReceiptLine> ReceiptLines { get; set; }

        public DbSet<Dispute> Disputes { get; set; }

        public DbSet<Cancellation> Cancellations { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Payment>(e =>
            {
                // Table name, schema and check rules.
                e.ToTable("Payments", "settlement", t =>
                {
                    // Amount must be positive.
                    t.HasCheckConstraint("CK_Payments_Amount_Positive", "[Amount] > 0");

                    // Advance needs a line; Delivery and Refund must not have a line.
                    t.HasCheckConstraint("CK_Payments_Kind_Line",
                        "([Kind] = 'Advance' AND [OrderLineId] IS NOT NULL) OR " +
                        "([Kind] IN ('Delivery','Refund') AND [OrderLineId] IS NULL)");
                });

                e.HasKey(p => p.Id);

                // Save enums as text (varchar).
                e.Property(p => p.Kind).HasConversion<string>().HasMaxLength(24).IsUnicode(false);
                e.Property(p => p.Method).HasConversion<string>().HasMaxLength(12).IsUnicode(false);

                // Money and text sizes.
                e.Property(p => p.Amount).HasPrecision(19, 2);
                e.Property(p => p.Reference).HasMaxLength(100);

                // datetime2(3)
                e.Property(p => p.OccurredAtUtc).HasPrecision(3);
                e.Property(p => p.RecordedAtUtc).HasPrecision(3);

                // A reference can be used only once per cooperative.
                e.HasIndex(p => new { p.CooperativeId, p.Reference }).IsUnique();

                // Fast lookup of payments by order, kind and line.
                e.HasIndex(p => new { p.OrderId, p.Kind, p.OrderLineId })
                    .IncludeProperties(p => p.Amount);
            });

            modelBuilder.Entity<Receipt>(e =>
            {
                e.ToTable("Receipts", "settlement", t =>
                {
                    // No negative amounts.
                    t.HasCheckConstraint("CK_Receipts_NonNegative",
                        "[ProduceTotal] >= 0 AND [FreightTotal] >= 0 AND [StorageTotal] >= 0 AND " +
                        "[InvoiceTotal] >= 0 AND [NetPaidAtIssue] >= 0 AND [DueAtIssue] >= 0 AND [CreditAtIssue] >= 0");

                    // Invoice = produce + freight + storage.
                    t.HasCheckConstraint("CK_Receipts_Invoice",
                        "[InvoiceTotal] = [ProduceTotal] + [FreightTotal] + [StorageTotal]");

                    // Due - credit = invoice - paid.
                    t.HasCheckConstraint("CK_Receipts_Balance",
                        "[DueAtIssue] - [CreditAtIssue] = [InvoiceTotal] - [NetPaidAtIssue]");

                    // Either due or credit must be zero.
                    t.HasCheckConstraint("CK_Receipts_DueOrCredit",
                        "[DueAtIssue] = 0 OR [CreditAtIssue] = 0");
                });

                e.HasKey(r => r.Id);

                // One receipt per order.
                e.HasIndex(r => r.OrderId).IsUnique();

                // Unique (OrderId, Id) so ReceiptLines can reference both together.
                e.HasAlternateKey(r => new { r.OrderId, r.Id });

                // Money columns.
                e.Property(r => r.ProduceTotal).HasPrecision(19, 2);
                e.Property(r => r.FreightTotal).HasPrecision(19, 2);
                e.Property(r => r.StorageTotal).HasPrecision(19, 2);
                e.Property(r => r.InvoiceTotal).HasPrecision(19, 2);
                e.Property(r => r.NetPaidAtIssue).HasPrecision(19, 2);
                e.Property(r => r.DueAtIssue).HasPrecision(19, 2);
                e.Property(r => r.CreditAtIssue).HasPrecision(19, 2);

                e.Property(r => r.IssuedAtUtc).HasPrecision(3);
            });


            modelBuilder.Entity<ReceiptLine>(e =>
            {
                e.ToTable("ReceiptLines", "settlement", t =>
                {
                    // 0 <= accepted <= delivered <= dispatched
                    t.HasCheckConstraint("CK_ReceiptLines_Quantities",
                        "[AcceptedG] >= 0 AND [AcceptedG] <= [DeliveredG] AND [DeliveredG] <= [DispatchedG]");

                    // A note is required when anything is short or rejected.
                    t.HasCheckConstraint("CK_ReceiptLines_Note",
                        "([DeliveredG] = [DispatchedG] AND [AcceptedG] = [DeliveredG]) OR LEN([DiscrepancyNote]) > 0");

                    // No negative money.
                    t.HasCheckConstraint("CK_ReceiptLines_NonNegative",
                        "[PricePerKg] >= 0 AND [AcceptedValue] >= 0 AND [FreightShare] >= 0 AND " +
                        "[StorageShare] >= 0 AND [AdvancePaidAtIssue] >= 0");
                });

                // Composite primary key.
                e.HasKey(l => new { l.ReceiptId, l.OrderLineId });

                // An order line can appear on only one receipt.
                e.HasIndex(l => l.OrderLineId).IsUnique();

                // Relation: Receipt (1) -> ReceiptLines (many).
                // (OrderId, ReceiptId) must match Receipts (OrderId, Id),
                // so a line can never be attached to another order's receipt.
                e.HasOne(l => l.Receipt)
                    .WithMany(r => r.Lines)
                    .HasForeignKey(l => new { l.OrderId, l.ReceiptId })
                    .HasPrincipalKey(r => new { r.OrderId, r.Id })
                    .OnDelete(DeleteBehavior.NoAction);

                e.Property(l => l.FarmLabel).HasMaxLength(160);
                e.Property(l => l.DiscrepancyNote).HasMaxLength(500);

                e.Property(l => l.PricePerKg).HasPrecision(19, 2);
                e.Property(l => l.AcceptedValue).HasPrecision(19, 2);
                e.Property(l => l.FreightShare).HasPrecision(19, 2);
                e.Property(l => l.StorageShare).HasPrecision(19, 2);
                e.Property(l => l.AdvancePaidAtIssue).HasPrecision(19, 2);
            });

            modelBuilder.Entity<Dispute>(e =>
            {
                e.ToTable("Disputes", "settlement", t =>
                {
                    // Reason must not be blank.
                    t.HasCheckConstraint("CK_Disputes_Reason", "LEN([Reason]) > 0");

                    // Open: all resolution fields empty. Resolved: all three filled.
                    t.HasCheckConstraint("CK_Disputes_Resolution",
                        "([Status] = 'Open' AND [Resolution] IS NULL AND [ResolvedBy] IS NULL AND [ResolvedAtUtc] IS NULL) OR " +
                        "([Status] = 'Resolved' AND LEN([Resolution]) > 0 AND [ResolvedBy] IS NOT NULL AND [ResolvedAtUtc] IS NOT NULL)");
                });

                e.HasKey(d => d.Id);

                // Relation: ReceiptLine (1) -> Disputes (many).
                e.HasOne(d => d.ReceiptLine)
                    .WithMany(l => l.Disputes)
                    .HasForeignKey(d => new { d.ReceiptId, d.OrderLineId })
                    .OnDelete(DeleteBehavior.NoAction);

                // Only one OPEN dispute per receipt line.
                e.HasIndex(d => new { d.ReceiptId, d.OrderLineId })
                    .IsUnique()
                    .HasFilter("[Status] = 'Open'");

                // Coordinator work list: open disputes by date.
                e.HasIndex(d => new { d.Status, d.OpenedAtUtc, d.Id });

                e.Property(d => d.Status).HasConversion<string>().HasMaxLength(12).IsUnicode(false);
                e.Property(d => d.Reason).HasMaxLength(500);
                e.Property(d => d.Resolution).HasMaxLength(500);

                e.Property(d => d.OpenedAtUtc).HasPrecision(3);
                e.Property(d => d.ResolvedAtUtc).HasPrecision(3);

                // SQL Server rowversion: changes automatically on every update.
                e.Property(d => d.Version).IsRowVersion();
            });

            modelBuilder.Entity<Cancellation>(e =>
            {
                e.ToTable("Cancellations", "settlement", t =>
                {
                    // Refundable credit cannot be negative.
                    t.HasCheckConstraint("CK_Cancellations_Refundable", "[RefundableAtCancellation] >= 0");
                });

                // OrderId is the primary key: one cancellation per order.
                e.HasKey(c => c.OrderId);

                // The ID comes from the order, so the database must not auto-generate it.
                e.Property(c => c.OrderId).ValueGeneratedNever();

                e.Property(c => c.RefundableAtCancellation).HasPrecision(19, 2);
                e.Property(c => c.Reason).HasMaxLength(500);
                e.Property(c => c.RecordedAtUtc).HasPrecision(3);
            });







        }



    }
}