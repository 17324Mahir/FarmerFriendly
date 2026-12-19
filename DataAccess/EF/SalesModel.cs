using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HarvestBridge.DAL.EF;

internal static class SalesModel
{
    public static void Configure(ModelBuilder model, bool sqlServer)
    {
        const string schema = "sales";
        var plan = model.Entity<SalesPlan>();
        plan.ToTable("Plans", schema, table =>
        {
            table.HasCheckConstraint("CK_Plans_State", "[State] IN ('Draft','Quoted','Confirmed','CancelPending','Cancelled','Completed')");
            table.HasCheckConstraint("CK_Plans_Round", "[Round] >= 0");
        });
        plan.Property(p => p.State).IsUnicode(false).HasMaxLength(32);
        if (sqlServer) plan.Property(p => p.Version).IsRowVersion();
        else plan.Property(p => p.Version).IsConcurrencyToken().ValueGeneratedNever();
        plan.HasIndex(p => new { p.CoordinatorId, p.State, p.Id });
        plan.HasIndex(p => new { p.TripId, p.State, p.Id });
        plan.HasOne<Cooperative>().WithMany().HasForeignKey(p => p.CooperativeId);
        plan.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.CoordinatorId);

        var member = model.Entity<PlanRequest>();
        member.ToTable("PlanRequests", schema);
        member.HasOne(m => m.Plan).WithMany(p => p.Requests).HasForeignKey(m => m.PlanId);
        member.HasOne<BuyerRequest>().WithMany().HasForeignKey(m => m.RequestId);
        member.HasIndex(m => new { m.PlanId, m.RequestId }).IsUnique();
        member.HasIndex(m => m.RequestId).IsUnique().HasFilter("[IsActive] = 1");
        member.HasAlternateKey(m => new { m.Id, m.PlanId, m.RequestId });

        var quote = model.Entity<QuoteVersion>();
        quote.ToTable("QuoteVersions", schema, table =>
        {
            table.HasCheckConstraint("CK_QuoteVersions_Revisions", "[Round] > 0 AND [RequestRevision] > 0");
            table.HasCheckConstraint("CK_QuoteVersions_Windows", "[DeliveryStartUtc] < [DeliveryEndUtc] AND [PickupFromUtc] < [PickupToUtc] AND [DeliverFromUtc] < [DeliverToUtc]");
        });
        quote.HasOne(q => q.PlanRequest).WithMany(m => m.Quotes).HasForeignKey(q => q.PlanRequestId);
        quote.HasOne<ApplicationUser>().WithMany().HasForeignKey(q => q.BuyerId);
        quote.HasOne<ApplicationUser>().WithMany().HasForeignKey(q => q.IssuedBy);
        quote.HasIndex(q => new { q.PlanRequestId, q.Round }).IsUnique();
        quote.HasAlternateKey(q => new { q.Id, q.PlanRequestId });
        quote.Property(q => q.Destination).HasMaxLength(240);
        quote.Property(q => q.TripDestination).HasMaxLength(240);

        var line = model.Entity<QuoteLine>();
        line.ToTable("QuoteLines", schema, table =>
        {
            table.HasCheckConstraint("CK_QuoteLines_Load", "[NetG] > 0 AND [GrossG] >= [NetG] AND [Crates] > 0 AND [OfferRevision] > 0");
            table.HasCheckConstraint("CK_QuoteLines_Value", "[PricePerKgBdt] >= 0 AND [ProduceValueBdt] >= 0 AND [FreightShareBdt] >= 0 AND [StorageFeeBdt] >= 0 AND [AdvanceDueBdt] >= 0");
            table.HasCheckConstraint("CK_QuoteLines_Window", "[PickupStartUtc] < [PickupEndUtc]");
            // SQLite stores EF decimals as text. Compare the bounded percentage numerically in its check.
            var percent = sqlServer ? "[ProduceAdvancePct]" : "CAST([ProduceAdvancePct] AS NUMERIC)";
            table.HasCheckConstraint("CK_QuoteLines_Term", $"([TermCode]='ProduceAdvance' AND [ProduceAdvancePct] IS NOT NULL AND {percent} > 0 AND {percent} <= 100) OR ([TermCode] IN ('CashOnDelivery','FreightOnlyAdvance') AND [ProduceAdvancePct] IS NULL)");
        });
        line.HasOne<QuoteVersion>().WithMany(q => q.Lines).HasForeignKey(l => l.QuoteVersionId);
        line.HasOne<Lot>().WithMany().HasForeignKey(l => l.LotId);
        // The grade belongs to the accepted snapshot even if the farmer revises the lot.
        line.HasOne<Grade>().WithMany().HasForeignKey(l => new { l.CropId, l.GradeId })
            .HasPrincipalKey(g => new { g.CropId, g.Id });
        line.HasOne<ApplicationUser>().WithMany().HasForeignKey(l => l.FarmerId);
        line.HasIndex(l => new { l.QuoteVersionId, l.LotId }).IsUnique();
        line.HasIndex(l => new { l.LotId, l.QuoteVersionId });
        line.HasAlternateKey(l => new { l.QuoteVersionId, l.Id });
        line.Property(l => l.FarmLabel).HasMaxLength(120);
        line.Property(l => l.PickupPoint).HasMaxLength(240);
        line.Property(l => l.PackingDetails).HasMaxLength(240);
        line.Property(l => l.TermCode).HasMaxLength(32).IsUnicode(false);

        var day = model.Entity<QuoteStorageDay>();
        day.ToTable("QuoteStorageDays", schema, table =>
            table.HasCheckConstraint("CK_QuoteStorageDays_Load", "[GrossG] > 0 AND [Crates] > 0 AND [FeeBdt] >= 0 AND [ProfileRevision] > 0"));
        day.HasOne<QuoteLine>().WithMany(l => l.StorageDays).HasForeignKey(d => d.QuoteLineId);
        day.HasIndex(d => new { d.QuoteLineId, d.BayDayId }).IsUnique();
        day.HasIndex(d => new { d.QuoteLineId, d.Date }).IsUnique();

        var consent = model.Entity<QuoteAcceptance>();
        consent.ToTable("QuoteAcceptances", schema).HasKey(a => a.QuoteVersionId);
        consent.Property(a => a.QuoteVersionId).ValueGeneratedNever();
        consent.HasOne<QuoteVersion>().WithOne(q => q.Acceptance).HasForeignKey<QuoteAcceptance>(a => a.QuoteVersionId);
        consent.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.AcceptedBy);

        var order = model.Entity<SalesOrder>();
        order.ToTable("Orders", schema);
        order.HasOne(o => o.Plan).WithMany().HasForeignKey(o => o.PlanId);
        order.HasOne<PlanRequest>().WithMany().HasForeignKey(o => new { o.PlanRequestId, o.PlanId, o.RequestId })
            .HasPrincipalKey(m => new { m.Id, m.PlanId, m.RequestId });
        order.HasOne(o => o.QuoteVersion).WithMany().HasForeignKey(o => new { o.QuoteVersionId, o.PlanRequestId })
            .HasPrincipalKey(q => new { q.Id, q.PlanRequestId });
        order.HasOne<QuoteAcceptance>().WithMany().HasForeignKey(o => o.QuoteVersionId);
        order.HasOne<BuyerRequest>().WithOne().HasForeignKey<SalesOrder>(o => o.RequestId);
        order.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.BuyerId);
        order.HasIndex(o => o.RequestId).IsUnique();
        order.HasIndex(o => o.QuoteVersionId).IsUnique();
        order.HasIndex(o => new { o.PlanId, o.Id }).IsUnique();
        order.HasIndex(o => new { o.BuyerId, o.ConfirmedAtUtc, o.Id });
        order.HasAlternateKey(o => new { o.Id, o.QuoteVersionId });

        var orderLine = model.Entity<OrderLine>();
        orderLine.ToTable("OrderLines", schema);
        orderLine.HasOne<SalesOrder>().WithMany(o => o.Lines).HasForeignKey(l => new { l.OrderId, l.QuoteVersionId })
            .HasPrincipalKey(o => new { o.Id, o.QuoteVersionId });
        orderLine.HasOne(l => l.QuoteLine).WithMany().HasForeignKey(l => new { l.QuoteVersionId, l.QuoteLineId })
            .HasPrincipalKey(l => new { l.QuoteVersionId, l.Id });
        orderLine.HasIndex(l => l.QuoteLineId).IsUnique();
        orderLine.HasAlternateKey(l => new { l.OrderId, l.Id });

        var audit = model.Entity<PlanEvent>();
        audit.ToTable("PlanEvents", schema);
        audit.HasOne<SalesPlan>().WithMany().HasForeignKey(e => e.PlanId);
        audit.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.ActorId);
        audit.HasOne<OrderLine>().WithMany().HasForeignKey(e => e.EvidenceOrderLineId);
        audit.Property(e => e.Kind).HasMaxLength(32).IsUnicode(false);
        audit.Property(e => e.EvidenceKind).HasMaxLength(32).IsUnicode(false);
        audit.Property(e => e.Reason).HasMaxLength(500);
        audit.Property(e => e.Action).HasMaxLength(240);
        audit.HasIndex(e => new { e.PlanId, e.AtUtc, e.Id });

        var command = model.Entity<CommandResult>();
        command.ToTable("CommandResults", schema);
        command.HasOne<Cooperative>().WithMany().HasForeignKey(c => c.CooperativeId);
        command.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.ActorId);
        command.HasIndex(c => new { c.CooperativeId, c.SubmissionKey }).IsUnique();
        command.Property(c => c.Operation).HasMaxLength(64).IsUnicode(false);
        command.Property(c => c.RequestHash).HasMaxLength(32).IsFixedLength();

        var utc = new ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        foreach (var entity in model.Model.GetEntityTypes().Where(e => e.GetSchema() == schema))
        {
            foreach (var key in entity.GetForeignKeys()) key.DeleteBehavior = DeleteBehavior.NoAction;
            foreach (var property in entity.GetProperties())
            {
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (type == typeof(decimal))
                {
                    property.SetPrecision(property.Name == nameof(QuoteLine.ProduceAdvancePct) ? 5 : 19);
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
