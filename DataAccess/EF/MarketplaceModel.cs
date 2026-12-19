using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HarvestBridge.DAL.EF
{
    internal static class MarketplaceModel
    {
        public static void Configure(ModelBuilder model, bool sqlServer)
        {
            const string schema = "market";

            // Crops
            var crop = model.Entity<Crop>();

            crop.ToTable("Crops", schema);

            crop.HasIndex(c => c.Name)
                .IsUnique();

            crop.HasData(new Crop
            {
                Id = 1,
                Name = "Tomatoes",
                IsActive = true
            });

            // Grades
            var grade = model.Entity<Grade>();

            grade.ToTable("Grades", schema);

            grade.HasOne(g => g.Crop)
                .WithMany()
                .HasForeignKey(g => g.CropId);

            grade.HasIndex(g => new { g.CropId, g.Code })
                .IsUnique();

            grade.HasAlternateKey(g => new { g.CropId, g.Id });

            // The portal and the Sales examples use crop 1, grade 2 for grade-A tomatoes.
            grade.HasData(new Grade
            {
                Id = 2,
                CropId = 1,
                Code = "A",
                IsActive = true
            });

            // SQLite stores decimal values as text.
            // Cast them for numeric comparisons in check constraints.
            var price = sqlServer
                ? "[PricePerKg]"
                : "CAST([PricePerKg] AS NUMERIC)";

            var percent = sqlServer
                ? "[AdvancePercent]"
                : "CAST([AdvancePercent] AS NUMERIC)";

            // Lots
            var lot = model.Entity<Lot>();

            lot.ToTable("Lots", schema, table =>
            {
                table.HasCheckConstraint(
                    "CK_Lots_AvailableG",
                    "[AvailableG] >= 0");

                table.HasCheckConstraint(
                    "CK_Lots_PricePerKg",
                    $"{price} >= 0");

                table.HasCheckConstraint(
                    "CK_Lots_PickupPoint",
                    "LTRIM(RTRIM([PickupPoint])) <> ''");

                table.HasCheckConstraint(
                    "CK_Lots_PickupWindow",
                    "[PickupStartUtc] < [PickupEndUtc]");

                table.HasCheckConstraint(
                    "CK_Lots_PublicationState",
                    "[PublicationState] IN ('Published','Withdrawn')");

                table.HasCheckConstraint(
                    "CK_Lots_OfferRevision",
                    "[OfferRevision] > 0");

                table.HasCheckConstraint(
                    "CK_Lots_PaymentTerm",
                    "([PaymentTerm] = 'ProduceAdvance' " +
                    "AND [AdvancePercent] IS NOT NULL " +
                    $"AND {percent} > 0 AND {percent} <= 100) OR " +
                    "([PaymentTerm] IN ('CashOnDelivery','FreightOnlyAdvance') " +
                    "AND [AdvancePercent] IS NULL)");
            });

            lot.Property(l => l.PricePerKg)
                .HasPrecision(19, 2);

            lot.Property(l => l.AdvancePercent)
                .HasPrecision(5, 2);

            lot.Property(l => l.PaymentTerm)
                .IsUnicode(false);

            lot.Property(l => l.PublicationState)
                .IsUnicode(false);

            lot.HasOne(l => l.Cooperative)
                .WithMany()
                .HasForeignKey(l => l.CooperativeId);

            lot.HasOne(l => l.Farmer)
                .WithMany()
                .HasForeignKey(l => l.FarmerId);

            lot.HasOne(l => l.Grade)
                .WithMany()
                .HasForeignKey(l => new { l.CropId, l.GradeId })
                .HasPrincipalKey(g => new { g.CropId, g.Id });

            var catalogueIndex = lot.HasIndex(l => new
            {
                l.CooperativeId,
                l.CropId,
                l.GradeId,
                l.PickupStartUtc,
                l.Id
            })
            .HasFilter(
                "[PublicationState] = 'Published' AND [AvailableG] > 0");

            if (sqlServer)
            {
                catalogueIndex.IncludeProperties(l => new
                {
                    l.PickupEndUtc,
                    l.AvailableG,
                    l.PricePerKg,
                    l.PaymentTerm
                });

                lot.Property(l => l.Version)
                    .IsRowVersion();
            }
            else
            {
                lot.Property(l => l.Version)
                    .IsConcurrencyToken()
                    .ValueGeneratedNever();
            }

            lot.HasIndex(l => new { l.FarmerId, l.Id });

            // Buyer requests
            var request = model.Entity<BuyerRequest>();

            request.ToTable("Requests", schema, table =>
            {
                table.HasCheckConstraint(
                    "CK_Requests_RequestedG",
                    "[RequestedG] > 0");

                table.HasCheckConstraint(
                    "CK_Requests_Destination",
                    "LTRIM(RTRIM([Destination])) <> ''");

                table.HasCheckConstraint(
                    "CK_Requests_DeliveryWindow",
                    "[DeliveryStartUtc] < [DeliveryEndUtc]");

                table.HasCheckConstraint(
                    "CK_Requests_StorageWindow",
                    "([StorageFrom] IS NULL AND [StorageUntil] IS NULL) OR " +
                    "([StorageFrom] IS NOT NULL AND [StorageUntil] IS NOT NULL " +
                    "AND [StorageFrom] < [StorageUntil])");

                table.HasCheckConstraint(
                    "CK_Requests_Status",
                    "[Status] IN ('Open','Fulfilled','Cancelled')");

                table.HasCheckConstraint(
                    "CK_Requests_Revision",
                    "[Revision] > 0");
            });

            request.Property(r => r.Status)
                .IsUnicode(false);

            request.HasOne(r => r.Cooperative)
                .WithMany()
                .HasForeignKey(r => r.CooperativeId);

            request.HasOne(r => r.Buyer)
                .WithMany()
                .HasForeignKey(r => r.BuyerId);

            request.HasOne(r => r.AssignedCoordinator)
                .WithMany()
                .HasForeignKey(r => r.AssignedCoordinatorId);

            request.HasOne(r => r.Grade)
                .WithMany()
                .HasForeignKey(r => new { r.CropId, r.GradeId })
                .HasPrincipalKey(g => new { g.CropId, g.Id });

            request.HasIndex(r => new
            {
                r.BuyerId,
                r.Status,
                r.Id
            });

            request.HasIndex(r => new
            {
                r.CooperativeId,
                r.Status,
                r.AssignedCoordinatorId,
                r.Id
            });

            if (sqlServer)
            {
                request.Property(r => r.Version)
                    .IsRowVersion();
            }
            else
            {
                request.Property(r => r.Version)
                    .IsConcurrencyToken()
                    .ValueGeneratedNever();
            }

            // Preferred lots for each request
            var requestLotRef = model.Entity<RequestLotRef>();

            requestLotRef.ToTable("RequestLotRefs", schema);

            requestLotRef.HasKey(r => new
            {
                r.RequestId,
                r.LotId
            });

            requestLotRef.HasOne(r => r.Request)
                .WithMany()
                .HasForeignKey(r => r.RequestId);

            requestLotRef.HasOne(r => r.Lot)
                .WithMany()
                .HasForeignKey(r => r.LotId);

            requestLotRef.HasIndex(r => new
            {
                r.LotId,
                r.RequestId
            });

            // One durable stock allocation for each accepted Sales order line.
            var allocation = model.Entity<LotAllocation>();

            allocation.ToTable("LotAllocations", schema, table =>
            {
                table.HasCheckConstraint(
                    "CK_LotAllocations_AllocatedG",
                    "[AllocatedG] > 0");

                table.HasCheckConstraint(
                    "CK_LotAllocations_State",
                    "[State] IN ('Reserved','Collected','Released','Returned')");
            });

            allocation.HasKey(a => a.OrderLineId);

            allocation.Property(a => a.OrderLineId)
                .ValueGeneratedNever();

            // The previous state is part of UPDATE's predicate even though
            // allocations do not need another rowversion column.
            // The lot has its own rowversion.
            allocation.Property(a => a.State)
                .HasMaxLength(24)
                .IsUnicode(false)
                .IsConcurrencyToken();

            allocation.HasOne(a => a.OrderLine)
                .WithOne()
                .HasForeignKey<LotAllocation>(a => a.OrderLineId);

            allocation.HasOne(a => a.Lot)
                .WithMany()
                .HasForeignKey(a => a.LotId);

            allocation.HasIndex(a => new
            {
                a.LotId,
                a.State,
                a.OrderLineId
            });

            // Restore UTC information when reading DateTime values.
            var utcConverter = new ValueConverter<DateTime, DateTime>(
                value => value,
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

            // Apply shared rules to Marketplace entities only.
            foreach (var entity in model.Model.GetEntityTypes()
                .Where(e => e.GetSchema() == schema))
            {
                foreach (var foreignKey in entity.GetForeignKeys())
                {
                    foreignKey.DeleteBehavior = DeleteBehavior.NoAction;
                }

                foreach (var property in entity.GetProperties())
                {
                    var propertyType =
                        Nullable.GetUnderlyingType(property.ClrType)
                        ?? property.ClrType;

                    if (propertyType == typeof(DateTime))
                    {
                        property.SetPrecision(3);
                        property.SetValueConverter(utcConverter);
                    }
                }
            }
        }
    }
}
