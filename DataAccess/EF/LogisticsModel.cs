
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HarvestBridge.DAL.EF;

internal static class LogisticsModel
{
    internal static void Configure(ModelBuilder model, bool sqlServer)
    {
        const string schema = "logistics";
        string Numeric(string column) => sqlServer ? column : $"CAST({column} AS NUMERIC)";

        var provider = model.Entity<Provider>();
        provider.ToTable("Providers", schema, table =>
        {
            table.HasCheckConstraint("CK_Providers_Kind", "[Kind] IN ('Transport','Storage')");
            table.HasCheckConstraint("CK_Providers_Name", "LTRIM(RTRIM([Name])) <> ''");
        });
        provider.Property(p => p.Kind).HasMaxLength(24).IsUnicode(false);
        provider.Property(p => p.Name).HasMaxLength(100);
        provider.HasOne<Cooperative>().WithMany().HasForeignKey(p => p.CooperativeId);
        provider.HasIndex(p => new { p.CooperativeId, p.Kind, p.Name }).IsUnique();
        provider.HasAlternateKey(p => new { p.Id, p.Kind });
        provider.HasData(
            new Provider { Id = 1, Kind = "Transport", Name = "Pilot Transport A" },
            new Provider { Id = 2, Kind = "Transport", Name = "Pilot Transport B" },
            new Provider { Id = 3, Kind = "Storage", Name = "Pilot Storage A" },
            new Provider { Id = 4, Kind = "Storage", Name = "Pilot Storage B" });

        var staff = model.Entity<ProviderStaff>();
        staff.ToTable("ProviderStaff", schema);
        staff.HasKey(s => new { s.ProviderId, s.UserId });
        staff.HasOne<Provider>().WithMany().HasForeignKey(s => s.ProviderId);
        staff.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.UserId);
        staff.HasIndex(s => new { s.UserId, s.ProviderId });

        var vehicle = model.Entity<Vehicle>();
        vehicle.ToTable("Vehicles", schema, table =>
        {
            table.HasCheckConstraint("CK_Vehicles_RatedCapacity", "[RatedGrossG] > 0 AND [RatedCrates] > 0");
            table.HasCheckConstraint("CK_Vehicles_Registration", "LTRIM(RTRIM([Registration])) <> ''");
            table.HasCheckConstraint("CK_Vehicles_ProviderKind", "[ProviderKind] = 'Transport'");
        });
        vehicle.Property(v => v.Registration).HasMaxLength(32);
        ProviderKind(vehicle, "Transport");
        vehicle.HasIndex(v => new { v.ProviderId, v.Registration }).IsUnique();
        Version(vehicle, sqlServer);

        var trip = model.Entity<Trip>();
        trip.ToTable("Trips", schema, table =>
        {
            table.HasCheckConstraint("CK_Trips_State", "[Status] IN ('Open','Dispatched','Completed','Cancelled')");
            table.HasCheckConstraint("CK_Trips_Destination", "LTRIM(RTRIM([Destination])) <> ''");
            table.HasCheckConstraint("CK_Trips_Windows", "[PickupFromUtc] < [PickupToUtc] AND [DeliverFromUtc] < [DeliverToUtc] AND [PickupFromUtc] < [DeliverToUtc]");
            table.HasCheckConstraint("CK_Trips_Capacity", "[MaxGrossG] > 0 AND [MaxCrates] > 0 AND [UsedGrossG] >= 0 AND [UsedGrossG] <= [MaxGrossG] AND [UsedCrates] >= 0 AND [UsedCrates] <= [MaxCrates]");
            table.HasCheckConstraint("CK_Trips_Fare", $"{Numeric("[FareBudgetBdt]")} >= 0 AND {Numeric("[CommittedFareBdt]")} >= 0 AND {Numeric("[CommittedFareBdt]")} <= {Numeric("[FareBudgetBdt]")}");
            table.HasCheckConstraint("CK_Trips_DriverRevision", "[DriverAssignmentRevision] > 0");
        });
        trip.Property(t => t.Destination).HasMaxLength(240);
        trip.Property(t => t.Status).HasMaxLength(24).IsUnicode(false);
        trip.Property(t => t.CancellationReason).HasMaxLength(500);
        trip.Property(t => t.FareBudgetBdt).HasPrecision(19, 2);
        trip.Property(t => t.CommittedFareBdt).HasPrecision(19, 2);
        trip.HasOne<Vehicle>().WithMany().HasForeignKey(t => t.VehicleId);
        trip.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.CoordinatorId);
        trip.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.DriverId);
        trip.HasIndex(t => new { t.CoordinatorId, t.Status, t.Id });
        trip.HasIndex(t => new { t.DriverId, t.Status, t.Id });
        var tripSearch = trip.HasIndex(t => new { t.Destination, t.Status, t.DeliverFromUtc });
        if (sqlServer)
            tripSearch.IncludeProperties(t => new {
                t.PickupFromUtc,
                t.PickupToUtc,
                t.DeliverToUtc,
                t.MaxGrossG,
                t.UsedGrossG,
                t.MaxCrates,
                t.UsedCrates,
                t.FareBudgetBdt,
                t.CommittedFareBdt
            });
        Version(trip, sqlServer);

        var offer = model.Entity<FareOffer>();
        offer.ToTable("FareOffers", schema, table =>
        {
            table.HasCheckConstraint("CK_FareOffers_Revision", "[Revision] > 0");
            table.HasCheckConstraint("CK_FareOffers_Amount", $"{Numeric("[AmountBdt]")} >= 0");
        });
        offer.Property(f => f.AmountBdt).HasPrecision(19, 2);
        offer.HasOne<Trip>().WithMany().HasForeignKey(f => f.TripId);
        offer.HasOne<SalesPlan>().WithMany().HasForeignKey(f => f.PlanId);
        offer.HasOne<ApplicationUser>().WithMany().HasForeignKey(f => f.ApprovedBy);
        offer.HasIndex(f => new { f.PlanId, f.Revision }).IsUnique();
        offer.HasAlternateKey(f => new { f.Id, f.TripId });

        var profile = model.Entity<StorageProfile>();
        profile.ToTable("StorageProfiles", schema, table =>
        {
            table.HasCheckConstraint("CK_StorageProfiles_Code", "LTRIM(RTRIM([ProfileCode])) <> ''");
            table.HasCheckConstraint("CK_StorageProfiles_Revision", "[Revision] > 0");
            table.HasCheckConstraint("CK_StorageProfiles_Factory", "[FactoryKind] IN ('VentilatedCrates','CoveredDry')");
            table.HasCheckConstraint("CK_StorageProfiles_ProviderKind", "[ProviderKind] = 'Storage'");
        });
        profile.Property(p => p.ProfileCode).HasMaxLength(40).IsUnicode(false);
        profile.Property(p => p.FactoryKind).HasMaxLength(24).IsUnicode(false);
        ProviderKind(profile, "Storage");
        profile.HasOne<Crop>().WithMany().HasForeignKey(p => p.CropId);
        profile.HasIndex(p => new { p.ProviderId, p.ProfileCode, p.Revision }).IsUnique();

        var bay = model.Entity<StorageBay>();
        bay.ToTable("Bays", schema, table =>
        {
            table.HasCheckConstraint("CK_Bays_Code", "LTRIM(RTRIM([Code])) <> ''");
            table.HasCheckConstraint("CK_Bays_Location", "LTRIM(RTRIM([Location])) <> ''");
            table.HasCheckConstraint("CK_Bays_ProviderKind", "[ProviderKind] = 'Storage'");
        });
        bay.Property(b => b.Code).HasMaxLength(40);
        bay.Property(b => b.Location).HasMaxLength(160);
        ProviderKind(bay, "Storage");
        bay.HasIndex(b => new { b.ProviderId, b.Code }).IsUnique();
        Version(bay, sqlServer);

        var day = model.Entity<BayDay>();
        day.ToTable("BayDays", schema, table =>
            table.HasCheckConstraint("CK_BayDays_Capacity", "[MaxGrossG] > 0 AND [MaxCrates] > 0 AND [UsedGrossG] >= 0 AND [UsedGrossG] <= [MaxGrossG] AND [UsedCrates] >= 0 AND [UsedCrates] <= [MaxCrates]"));
        day.Property(d => d.LocalDate).HasColumnType("date");
        day.HasOne<StorageBay>().WithMany().HasForeignKey(d => d.BayId);
        day.HasOne<StorageProfile>().WithMany().HasForeignKey(d => d.ProfileId);
        day.HasIndex(d => new { d.BayId, d.LocalDate }).IsUnique();
        var daySearch = day.HasIndex(d => new { d.LocalDate, d.BayId });
        if (sqlServer)
            daySearch.IncludeProperties(d => new { d.ProfileId, d.MaxGrossG, d.UsedGrossG, d.MaxCrates, d.UsedCrates });
        Version(day, sqlServer);

        var transport = model.Entity<TripReservation>();
        transport.ToTable("TripReservations", schema, table =>
        {
            table.HasCheckConstraint("CK_TripReservations_Load", "[GrossG] > 0 AND [Crates] > 0");
            table.HasCheckConstraint("CK_TripReservations_Freight", $"{Numeric("[FreightShareBdt]")} >= 0");
            table.HasCheckConstraint("CK_TripReservations_State", "[State] IN ('Held','Collected','Dispatched','Released','Received')");
        });
        transport.Property(r => r.State).HasMaxLength(24).IsUnicode(false);
        transport.Property(r => r.FreightShareBdt).HasPrecision(19, 2);
        transport.HasOne<Trip>().WithMany().HasForeignKey(r => r.TripId);
        transport.HasOne<OrderLine>().WithMany().HasForeignKey(r => r.OrderLineId);
        transport.HasOne<FareOffer>().WithMany().HasForeignKey(r => new { r.FareOfferId, r.TripId })
            .HasPrincipalKey(f => new { f.Id, f.TripId });
        transport.HasIndex(r => r.OrderLineId).IsUnique();
        transport.HasIndex(r => new { r.TripId, r.State, r.OrderLineId });
        Version(transport, sqlServer);

        var storage = model.Entity<StorageReservation>();
        storage.ToTable("StorageReservations", schema, table =>
        {
            table.HasCheckConstraint("CK_StorageReservations_Load", "[GrossG] > 0 AND [Crates] > 0");
            table.HasCheckConstraint("CK_StorageReservations_State", "[State] IN ('Held','Occupied','Released')");
        });
        storage.Property(r => r.State).HasMaxLength(24).IsUnicode(false);
        storage.HasOne<OrderLine>().WithMany().HasForeignKey(r => r.OrderLineId);
        storage.HasOne<BayDay>().WithMany().HasForeignKey(r => r.BayDayId);
        storage.HasOne<StorageProfile>().WithMany().HasForeignKey(r => r.ProfileId);
        storage.HasIndex(r => new { r.OrderLineId, r.BayDayId }).IsUnique();
        storage.HasIndex(r => new { r.BayDayId, r.State, r.OrderLineId });
        Version(storage, sqlServer);

        var handling = model.Entity<HandlingEvent>();
        handling.ToTable("HandlingEvents", schema, table =>
        {
            table.HasCheckConstraint("CK_HandlingEvents_Kind", "[Kind] IN ('Collected','InStorage','StorageReleased','Returned','Dispatched','Received')");
            table.HasCheckConstraint("CK_HandlingEvents_Dispatch", "([Kind] = 'Dispatched' AND [DispatchedNetG] IS NOT NULL AND [DispatchedNetG] > 0) OR ([Kind] <> 'Dispatched' AND [DispatchedNetG] IS NULL)");
            table.HasCheckConstraint("CK_HandlingEvents_Intake", "[Kind] <> 'InStorage' OR ([ProfileId] IS NOT NULL AND [ChecklistEvidence] IS NOT NULL AND LTRIM(RTRIM([ChecklistEvidence])) <> '')");
        });
        handling.Property(h => h.Kind).HasMaxLength(24).IsUnicode(false);
        handling.Property(h => h.ChecklistEvidence).HasMaxLength(2000);
        handling.HasOne<OrderLine>().WithMany().HasForeignKey(h => h.OrderLineId);
        handling.HasOne<ApplicationUser>().WithMany().HasForeignKey(h => h.ActorId);
        handling.HasOne<StorageProfile>().WithMany().HasForeignKey(h => h.ProfileId);
        handling.HasIndex(h => new { h.OrderLineId, h.Kind }).IsUnique();
        handling.HasIndex(h => new { h.OrderLineId, h.AtUtc, h.Id });

        var utc = new ValueConverter<DateTime, DateTime>(value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        foreach (var entity in model.Model.GetEntityTypes().Where(e => e.GetSchema() == schema))
        {
            foreach (var key in entity.GetForeignKeys()) key.DeleteBehavior = DeleteBehavior.NoAction;
            foreach (var property in entity.GetProperties())
            {
                if ((Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateTime))
                {
                    property.SetPrecision(3);
                    property.SetValueConverter(utc);
                }
            }
        }
    }

    private static void ProviderKind<T>(EntityTypeBuilder<T> entity, string kind) where T : class
    {
        entity.Property<string>("ProviderKind").IsRequired().HasMaxLength(24).IsUnicode(false).HasDefaultValue(kind);
        entity.HasOne<Provider>().WithMany().HasForeignKey("ProviderId", "ProviderKind")
            .HasPrincipalKey(p => new { p.Id, p.Kind });
    }

    private static void Version<T>(EntityTypeBuilder<T> entity, bool sqlServer) where T : class
    {
        if (sqlServer) entity.Property<byte[]>("Version").IsRowVersion();
        else entity.Property<byte[]>("Version").IsConcurrencyToken().ValueGeneratedNever();
    }
}
