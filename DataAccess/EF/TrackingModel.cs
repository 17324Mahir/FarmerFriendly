
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HarvestBridge.DAL.EF;

internal static class TrackingModel
{
    internal static void Configure(ModelBuilder model, bool sqlServer)
    {
        const string schema = "tracking";
        string Numeric(string column) => sqlServer ? column : $"CAST({column} AS NUMERIC)";

        var session = model.Entity<TrackingSession>();
        session.ToTable("Sessions", schema, table =>
        {
            table.HasCheckConstraint("CK_TrackingSessions_Assignment", "[DriverAssignmentRevision] > 0");
            table.HasCheckConstraint("CK_TrackingSessions_End", "([EndedAtUtc] IS NULL AND [EndReason] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedAtUtc] >= [StartedAtUtc] AND [EndReason] IS NOT NULL AND LTRIM(RTRIM([EndReason])) <> '')");
        });
        session.Property(s => s.EndReason).HasMaxLength(64).IsUnicode(false);
        session.HasOne<Trip>().WithMany().HasForeignKey(s => s.TripId);
        session.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.DriverId);
        session.HasIndex(s => s.TripId).IsUnique().HasFilter("[EndedAtUtc] IS NULL");
        session.HasIndex(s => new { s.TripId, s.DriverAssignmentRevision, s.StartedAtUtc })
            .IsDescending(false, false, true);
        if (sqlServer) session.Property(s => s.Version).IsRowVersion();
        else session.Property(s => s.Version).IsConcurrencyToken().ValueGeneratedNever();

        var sample = model.Entity<TrackingSample>();
        sample.ToTable("Samples", schema, table =>
        {
            table.HasCheckConstraint("CK_TrackingSamples_Latitude", $"{Numeric("[Latitude]")} >= -90 AND {Numeric("[Latitude]")} <= 90");
            table.HasCheckConstraint("CK_TrackingSamples_Longitude", $"{Numeric("[Longitude]")} >= -180 AND {Numeric("[Longitude]")} <= 180");
            table.HasCheckConstraint("CK_TrackingSamples_Accuracy", $"{Numeric("[AccuracyM]")} >= 0");
        });
        sample.Property(s => s.Latitude).HasPrecision(9, 6);
        sample.Property(s => s.Longitude).HasPrecision(9, 6);
        sample.Property(s => s.AccuracyM).HasPrecision(10, 2);
        sample.HasOne<TrackingSession>().WithMany().HasForeignKey(s => s.SessionId);
        sample.HasIndex(s => new { s.SessionId, s.SampleId }).IsUnique();
        var lastFix = sample.HasIndex(s => new { s.SessionId, s.CapturedAtUtc, s.Id })
            .IsDescending(false, true, false);
        if (sqlServer)
            lastFix.IncludeProperties(s => new { s.Latitude, s.Longitude, s.AccuracyM, s.ReceivedAtUtc });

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
}
