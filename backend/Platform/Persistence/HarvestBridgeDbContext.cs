using HarvestBridge.Api.Platform.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Platform.Persistence;

public sealed class HarvestBridgeDbContext(DbContextOptions<HarvestBridgeDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>(options)
{
    public DbSet<Cooperative> Cooperatives => Set<Cooperative>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);

        const string schema = "identity";
        model.Entity<Cooperative>(cooperative =>
        {
            cooperative.ToTable("Cooperatives", schema, table =>
                table.HasCheckConstraint("CK_Cooperatives_Pilot",
                    "[Id] = 1 AND [TimeZoneId] = 'Asia/Dhaka' AND [Currency] = 'BDT'"));
            cooperative.Property(c => c.Id).ValueGeneratedNever();
            cooperative.Property(c => c.Name).HasMaxLength(120);
            cooperative.Property(c => c.TimeZoneId).HasMaxLength(64).IsUnicode(false);
            cooperative.Property(c => c.Currency).HasMaxLength(3).IsUnicode(false).IsFixedLength();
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
            user.HasOne<Cooperative>().WithMany().HasForeignKey(u => u.CooperativeId)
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
                SeedRole(6, ParticipantRoles.Driver));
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

    private static IdentityRole<int> SeedRole(int id, string name) => new()
    {
        Id = id,
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = $"pilot-{id}-v1"
    };
}
