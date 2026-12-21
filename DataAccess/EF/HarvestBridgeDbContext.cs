
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.EF;

public class HarvestBridgeDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>
{
    public HarvestBridgeDbContext(
        DbContextOptions<HarvestBridgeDbContext> options)
        : base(options)
    {
    }

    protected HarvestBridgeDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<Cooperative> Cooperatives => Set<Cooperative>();
    public DbSet<Crop> Crops => Set<Crop>();
    public DbSet<Grade> Grades => Set<Grade>();
    public DbSet<Lot> Lots => Set<Lot>();
    public DbSet<BuyerRequest> Requests => Set<BuyerRequest>();
    public DbSet<RequestLotRef> RequestLotRefs => Set<RequestLotRef>();
    public DbSet<LotAllocation> LotAllocations => Set<LotAllocation>();

    public DbSet<Provider> Providers => Set<Provider>();
    public DbSet<ProviderStaff> ProviderStaff => Set<ProviderStaff>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<FareOffer> FareOffers => Set<FareOffer>();
    public DbSet<StorageProfile> StorageProfiles => Set<StorageProfile>();
    public DbSet<StorageBay> StorageBays => Set<StorageBay>();
    public DbSet<BayDay> BayDays => Set<BayDay>();
    public DbSet<TripReservation> TripReservations => Set<TripReservation>();
    public DbSet<StorageReservation> StorageReservations => Set<StorageReservation>();
    public DbSet<HandlingEvent> HandlingEvents => Set<HandlingEvent>();
    public DbSet<TrackingSession> TrackingSessions => Set<TrackingSession>();
    public DbSet<TrackingSample> TrackingSamples => Set<TrackingSample>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);

        SalesModel.Configure(model, Database.IsSqlServer());
        SettlementModel.Configure(model, Database.IsSqlServer());
        MarketplaceModel.Configure(model, Database.IsSqlServer());
        LogisticsModel.Configure(model, Database.IsSqlServer());
        TrackingModel.Configure(model, Database.IsSqlServer());

        const string schema = "identity";

        model.Entity<Cooperative>(cooperative =>
        {
            cooperative.ToTable("Cooperatives", schema, table =>
                table.HasCheckConstraint(
                    "CK_Cooperatives_Pilot",
                    "[Id] = 1 AND [TimeZoneId] = 'Asia/Dhaka' AND [Currency] = 'BDT'"));

            cooperative.Property(c => c.Id).ValueGeneratedNever();
            cooperative.Property(c => c.Name).HasMaxLength(120);
            cooperative.Property(c => c.TimeZoneId).HasMaxLength(64).IsUnicode(false);
            cooperative.Property(c => c.Currency)
                .HasMaxLength(3).IsUnicode(false).IsFixedLength();

            cooperative.HasData(new Cooperative
            {
                Id = Cooperative.PilotId,
                Name = "HarvestBridge Cooperative",
                TimeZoneId = "Asia/Dhaka",
                Currency = "BDT"
            });
        });

        model.Entity<ApplicationUser>(user =>
        {
            user.ToTable("Users", schema);
            user.Property(u => u.DisplayName).HasMaxLength(120);
            user.Property(u => u.Email).IsRequired();
            user.Property(u => u.NormalizedEmail).IsRequired();
            user.HasIndex(u => u.NormalizedEmail).IsUnique();

            user.HasOne<Cooperative>()
                .WithMany()
                .HasForeignKey(u => u.CooperativeId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        model.Entity<IdentityRole<int>>(role =>
        {
            role.ToTable("Roles", schema);
            role.HasData(
                SeedRole(1, ParticipantRoles.Farmer),
                SeedRole(2, ParticipantRoles.Buyer),
                SeedRole(3, ParticipantRoles.Coordinator),
                SeedRole(4, ParticipantRoles.TransportOperator),
                SeedRole(5, ParticipantRoles.StorageOperator),
                SeedRole(6, ParticipantRoles.Driver),
                SeedRole(7, ParticipantRoles.Admin));
        });

        model.Entity<IdentityUserRole<int>>(userRole =>
        {
            userRole.ToTable("UserRoles", schema);
            userRole.HasIndex(r => r.UserId).IsUnique();
        });

        model.Entity<IdentityUserClaim<int>>().ToTable("UserClaims", schema);
        model.Entity<IdentityRoleClaim<int>>().ToTable("RoleClaims", schema);
        model.Entity<IdentityUserLogin<int>>().ToTable("UserLogins", schema);
        model.Entity<IdentityUserToken<int>>().ToTable("UserTokens", schema);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        SetPortableVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        SetPortableVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void SetPortableVersions()
    {
        if (Database.IsSqlServer())
            return;

        foreach (var plan in ChangeTracker.Entries<SalesPlan>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            plan.Property(p => p.Version).CurrentValue =
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);
        }

        foreach (var dispute in ChangeTracker.Entries<Dispute>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            dispute.Property(d => d.Version).CurrentValue =
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);
        }

        foreach (var lot in ChangeTracker.Entries<Lot>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            lot.Property(l => l.Version).CurrentValue =
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);
        }

        foreach (var request in ChangeTracker.Entries<BuyerRequest>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            request.Property(r => r.Version).CurrentValue =
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);
        }

        SetPortableVersion<Vehicle>();
        SetPortableVersion<Trip>();
        SetPortableVersion<StorageBay>();
        SetPortableVersion<BayDay>();
        SetPortableVersion<TripReservation>();
        SetPortableVersion<StorageReservation>();
        SetPortableVersion<TrackingSession>();
    }

    private void SetPortableVersion<T>() where T : class
    {
        foreach (var entry in ChangeTracker.Entries<T>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            entry.Property("Version").CurrentValue =
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);
        }
    }

    private static IdentityRole<int> SeedRole(int id, string name) => new()
    {
        Id = id,
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = $"pilot-{id}-v1"
    };
}
