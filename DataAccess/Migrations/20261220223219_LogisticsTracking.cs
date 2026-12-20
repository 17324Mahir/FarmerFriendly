using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace HarvestBridge.DAL.Migrations
{
    /// <inheritdoc />
    public partial class LogisticsTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "logistics");

            migrationBuilder.EnsureSchema(
                name: "tracking");

            migrationBuilder.CreateTable(
                name: "Providers",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CooperativeId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Providers", x => x.Id);
                    table.UniqueConstraint("AK_Providers_Id_Kind", x => new { x.Id, x.Kind });
                    table.CheckConstraint("CK_Providers_Kind", "[Kind] IN ('Transport','Storage')");
                    table.CheckConstraint("CK_Providers_Name", "LTRIM(RTRIM([Name])) <> ''");
                    table.ForeignKey(
                        name: "FK_Providers_Cooperatives_CooperativeId",
                        column: x => x.CooperativeId,
                        principalSchema: "identity",
                        principalTable: "Cooperatives",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Bays",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProviderId = table.Column<long>(type: "bigint", nullable: false),
                    ProviderKind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, defaultValue: "Storage"),
                    Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bays", x => x.Id);
                    table.CheckConstraint("CK_Bays_Code", "LTRIM(RTRIM([Code])) <> ''");
                    table.CheckConstraint("CK_Bays_Location", "LTRIM(RTRIM([Location])) <> ''");
                    table.CheckConstraint("CK_Bays_ProviderKind", "[ProviderKind] = 'Storage'");
                    table.ForeignKey(
                        name: "FK_Bays_Providers_ProviderId_ProviderKind",
                        columns: x => new { x.ProviderId, x.ProviderKind },
                        principalSchema: "logistics",
                        principalTable: "Providers",
                        principalColumns: new[] { "Id", "Kind" });
                });

            migrationBuilder.CreateTable(
                name: "ProviderStaff",
                schema: "logistics",
                columns: table => new
                {
                    ProviderId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderStaff", x => new { x.ProviderId, x.UserId });
                    table.ForeignKey(
                        name: "FK_ProviderStaff_Providers_ProviderId",
                        column: x => x.ProviderId,
                        principalSchema: "logistics",
                        principalTable: "Providers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProviderStaff_Users_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StorageProfiles",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProviderId = table.Column<long>(type: "bigint", nullable: false),
                    ProviderKind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, defaultValue: "Storage"),
                    CropId = table.Column<long>(type: "bigint", nullable: false),
                    ProfileCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    FactoryKind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorageProfiles", x => x.Id);
                    table.CheckConstraint("CK_StorageProfiles_Code", "LTRIM(RTRIM([ProfileCode])) <> ''");
                    table.CheckConstraint("CK_StorageProfiles_Factory", "[FactoryKind] IN ('VentilatedCrates','CoveredDry')");
                    table.CheckConstraint("CK_StorageProfiles_ProviderKind", "[ProviderKind] = 'Storage'");
                    table.CheckConstraint("CK_StorageProfiles_Revision", "[Revision] > 0");
                    table.ForeignKey(
                        name: "FK_StorageProfiles_Crops_CropId",
                        column: x => x.CropId,
                        principalSchema: "market",
                        principalTable: "Crops",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StorageProfiles_Providers_ProviderId_ProviderKind",
                        columns: x => new { x.ProviderId, x.ProviderKind },
                        principalSchema: "logistics",
                        principalTable: "Providers",
                        principalColumns: new[] { "Id", "Kind" });
                });

            migrationBuilder.CreateTable(
                name: "Vehicles",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProviderId = table.Column<long>(type: "bigint", nullable: false),
                    ProviderKind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, defaultValue: "Transport"),
                    Registration = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RatedGrossG = table.Column<long>(type: "bigint", nullable: false),
                    RatedCrates = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vehicles", x => x.Id);
                    table.CheckConstraint("CK_Vehicles_ProviderKind", "[ProviderKind] = 'Transport'");
                    table.CheckConstraint("CK_Vehicles_RatedCapacity", "[RatedGrossG] > 0 AND [RatedCrates] > 0");
                    table.CheckConstraint("CK_Vehicles_Registration", "LTRIM(RTRIM([Registration])) <> ''");
                    table.ForeignKey(
                        name: "FK_Vehicles_Providers_ProviderId_ProviderKind",
                        columns: x => new { x.ProviderId, x.ProviderKind },
                        principalSchema: "logistics",
                        principalTable: "Providers",
                        principalColumns: new[] { "Id", "Kind" });
                });

            migrationBuilder.CreateTable(
                name: "BayDays",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BayId = table.Column<long>(type: "bigint", nullable: false),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ProfileId = table.Column<long>(type: "bigint", nullable: false),
                    MaxGrossG = table.Column<long>(type: "bigint", nullable: false),
                    MaxCrates = table.Column<int>(type: "int", nullable: false),
                    UsedGrossG = table.Column<long>(type: "bigint", nullable: false),
                    UsedCrates = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BayDays", x => x.Id);
                    table.CheckConstraint("CK_BayDays_Capacity", "[MaxGrossG] > 0 AND [MaxCrates] > 0 AND [UsedGrossG] >= 0 AND [UsedGrossG] <= [MaxGrossG] AND [UsedCrates] >= 0 AND [UsedCrates] <= [MaxCrates]");
                    table.ForeignKey(
                        name: "FK_BayDays_Bays_BayId",
                        column: x => x.BayId,
                        principalSchema: "logistics",
                        principalTable: "Bays",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BayDays_StorageProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalSchema: "logistics",
                        principalTable: "StorageProfiles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "HandlingEvents",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderLineId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    ActorId = table.Column<int>(type: "int", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DispatchedNetG = table.Column<long>(type: "bigint", nullable: true),
                    ProfileId = table.Column<long>(type: "bigint", nullable: true),
                    ChecklistEvidence = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HandlingEvents", x => x.Id);
                    table.CheckConstraint("CK_HandlingEvents_Dispatch", "([Kind] = 'Dispatched' AND [DispatchedNetG] IS NOT NULL AND [DispatchedNetG] > 0) OR ([Kind] <> 'Dispatched' AND [DispatchedNetG] IS NULL)");
                    table.CheckConstraint("CK_HandlingEvents_Intake", "[Kind] <> 'InStorage' OR ([ProfileId] IS NOT NULL AND [ChecklistEvidence] IS NOT NULL AND LTRIM(RTRIM([ChecklistEvidence])) <> '')");
                    table.CheckConstraint("CK_HandlingEvents_Kind", "[Kind] IN ('Collected','InStorage','StorageReleased','Returned','Dispatched','Received')");
                    table.ForeignKey(
                        name: "FK_HandlingEvents_OrderLines_OrderLineId",
                        column: x => x.OrderLineId,
                        principalSchema: "sales",
                        principalTable: "OrderLines",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_HandlingEvents_StorageProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalSchema: "logistics",
                        principalTable: "StorageProfiles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_HandlingEvents_Users_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Trips",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VehicleId = table.Column<long>(type: "bigint", nullable: false),
                    CoordinatorId = table.Column<int>(type: "int", nullable: false),
                    DriverId = table.Column<int>(type: "int", nullable: true),
                    DriverAssignmentRevision = table.Column<int>(type: "int", nullable: false),
                    Destination = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    PickupFromUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    PickupToUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DeliverFromUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DeliverToUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    MaxGrossG = table.Column<long>(type: "bigint", nullable: false),
                    MaxCrates = table.Column<int>(type: "int", nullable: false),
                    UsedGrossG = table.Column<long>(type: "bigint", nullable: false),
                    UsedCrates = table.Column<int>(type: "int", nullable: false),
                    FareBudgetBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    CommittedFareBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    DispatchedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CancellationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Trips", x => x.Id);
                    table.CheckConstraint("CK_Trips_Capacity", "[MaxGrossG] > 0 AND [MaxCrates] > 0 AND [UsedGrossG] >= 0 AND [UsedGrossG] <= [MaxGrossG] AND [UsedCrates] >= 0 AND [UsedCrates] <= [MaxCrates]");
                    table.CheckConstraint("CK_Trips_Destination", "LTRIM(RTRIM([Destination])) <> ''");
                    table.CheckConstraint("CK_Trips_DriverRevision", "[DriverAssignmentRevision] > 0");
                    table.CheckConstraint("CK_Trips_Fare", "[FareBudgetBdt] >= 0 AND [CommittedFareBdt] >= 0 AND [CommittedFareBdt] <= [FareBudgetBdt]");
                    table.CheckConstraint("CK_Trips_State", "[Status] IN ('Open','Dispatched','Completed','Cancelled')");
                    table.CheckConstraint("CK_Trips_Windows", "[PickupFromUtc] < [PickupToUtc] AND [DeliverFromUtc] < [DeliverToUtc] AND [PickupFromUtc] < [DeliverToUtc]");
                    table.ForeignKey(
                        name: "FK_Trips_Users_CoordinatorId",
                        column: x => x.CoordinatorId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Trips_Users_DriverId",
                        column: x => x.DriverId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Trips_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalSchema: "logistics",
                        principalTable: "Vehicles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StorageReservations",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderLineId = table.Column<long>(type: "bigint", nullable: false),
                    BayDayId = table.Column<long>(type: "bigint", nullable: false),
                    ProfileId = table.Column<long>(type: "bigint", nullable: false),
                    GrossG = table.Column<long>(type: "bigint", nullable: false),
                    Crates = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorageReservations", x => x.Id);
                    table.CheckConstraint("CK_StorageReservations_Load", "[GrossG] > 0 AND [Crates] > 0");
                    table.CheckConstraint("CK_StorageReservations_State", "[State] IN ('Held','Occupied','Released')");
                    table.ForeignKey(
                        name: "FK_StorageReservations_BayDays_BayDayId",
                        column: x => x.BayDayId,
                        principalSchema: "logistics",
                        principalTable: "BayDays",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StorageReservations_OrderLines_OrderLineId",
                        column: x => x.OrderLineId,
                        principalSchema: "sales",
                        principalTable: "OrderLines",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StorageReservations_StorageProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalSchema: "logistics",
                        principalTable: "StorageProfiles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "FareOffers",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TripId = table.Column<long>(type: "bigint", nullable: false),
                    PlanId = table.Column<long>(type: "bigint", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    AmountBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    ApprovedBy = table.Column<int>(type: "int", nullable: false),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FareOffers", x => x.Id);
                    table.UniqueConstraint("AK_FareOffers_Id_TripId", x => new { x.Id, x.TripId });
                    table.CheckConstraint("CK_FareOffers_Amount", "[AmountBdt] >= 0");
                    table.CheckConstraint("CK_FareOffers_Revision", "[Revision] > 0");
                    table.ForeignKey(
                        name: "FK_FareOffers_Plans_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "sales",
                        principalTable: "Plans",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FareOffers_Trips_TripId",
                        column: x => x.TripId,
                        principalSchema: "logistics",
                        principalTable: "Trips",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FareOffers_Users_ApprovedBy",
                        column: x => x.ApprovedBy,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Sessions",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TripId = table.Column<long>(type: "bigint", nullable: false),
                    DriverId = table.Column<int>(type: "int", nullable: false),
                    DriverAssignmentRevision = table.Column<int>(type: "int", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    EndedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    EndReason = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sessions", x => x.Id);
                    table.CheckConstraint("CK_TrackingSessions_Assignment", "[DriverAssignmentRevision] > 0");
                    table.CheckConstraint("CK_TrackingSessions_End", "([EndedAtUtc] IS NULL AND [EndReason] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedAtUtc] >= [StartedAtUtc] AND [EndReason] IS NOT NULL AND LTRIM(RTRIM([EndReason])) <> '')");
                    table.ForeignKey(
                        name: "FK_Sessions_Trips_TripId",
                        column: x => x.TripId,
                        principalSchema: "logistics",
                        principalTable: "Trips",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Sessions_Users_DriverId",
                        column: x => x.DriverId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TripReservations",
                schema: "logistics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TripId = table.Column<long>(type: "bigint", nullable: false),
                    OrderLineId = table.Column<long>(type: "bigint", nullable: false),
                    FareOfferId = table.Column<long>(type: "bigint", nullable: false),
                    GrossG = table.Column<long>(type: "bigint", nullable: false),
                    Crates = table.Column<int>(type: "int", nullable: false),
                    FreightShareBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    State = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripReservations", x => x.Id);
                    table.CheckConstraint("CK_TripReservations_Freight", "[FreightShareBdt] >= 0");
                    table.CheckConstraint("CK_TripReservations_Load", "[GrossG] > 0 AND [Crates] > 0");
                    table.CheckConstraint("CK_TripReservations_State", "[State] IN ('Held','Collected','Dispatched','Released','Received')");
                    table.ForeignKey(
                        name: "FK_TripReservations_FareOffers_FareOfferId_TripId",
                        columns: x => new { x.FareOfferId, x.TripId },
                        principalSchema: "logistics",
                        principalTable: "FareOffers",
                        principalColumns: new[] { "Id", "TripId" });
                    table.ForeignKey(
                        name: "FK_TripReservations_OrderLines_OrderLineId",
                        column: x => x.OrderLineId,
                        principalSchema: "sales",
                        principalTable: "OrderLines",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TripReservations_Trips_TripId",
                        column: x => x.TripId,
                        principalSchema: "logistics",
                        principalTable: "Trips",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Samples",
                schema: "tracking",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SessionId = table.Column<long>(type: "bigint", nullable: false),
                    SampleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CapturedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Latitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    Longitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    AccuracyM = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Samples", x => x.Id);
                    table.CheckConstraint("CK_TrackingSamples_Accuracy", "[AccuracyM] >= 0");
                    table.CheckConstraint("CK_TrackingSamples_Latitude", "[Latitude] >= -90 AND [Latitude] <= 90");
                    table.CheckConstraint("CK_TrackingSamples_Longitude", "[Longitude] >= -180 AND [Longitude] <= 180");
                    table.ForeignKey(
                        name: "FK_Samples_Sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "tracking",
                        principalTable: "Sessions",
                        principalColumn: "Id");
                });

            migrationBuilder.InsertData(
                schema: "logistics",
                table: "Providers",
                columns: new[] { "Id", "CooperativeId", "IsActive", "Kind", "Name" },
                values: new object[,]
                {
                    { 1L, 1, true, "Transport", "Pilot Transport A" },
                    { 2L, 1, true, "Transport", "Pilot Transport B" },
                    { 3L, 1, true, "Storage", "Pilot Storage A" },
                    { 4L, 1, true, "Storage", "Pilot Storage B" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_BayDays_BayId_LocalDate",
                schema: "logistics",
                table: "BayDays",
                columns: new[] { "BayId", "LocalDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BayDays_LocalDate_BayId",
                schema: "logistics",
                table: "BayDays",
                columns: new[] { "LocalDate", "BayId" })
                .Annotation("SqlServer:Include", new[] { "ProfileId", "MaxGrossG", "UsedGrossG", "MaxCrates", "UsedCrates" });

            migrationBuilder.CreateIndex(
                name: "IX_BayDays_ProfileId",
                schema: "logistics",
                table: "BayDays",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_Bays_ProviderId_Code",
                schema: "logistics",
                table: "Bays",
                columns: new[] { "ProviderId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Bays_ProviderId_ProviderKind",
                schema: "logistics",
                table: "Bays",
                columns: new[] { "ProviderId", "ProviderKind" });

            migrationBuilder.CreateIndex(
                name: "IX_FareOffers_ApprovedBy",
                schema: "logistics",
                table: "FareOffers",
                column: "ApprovedBy");

            migrationBuilder.CreateIndex(
                name: "IX_FareOffers_PlanId_Revision",
                schema: "logistics",
                table: "FareOffers",
                columns: new[] { "PlanId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FareOffers_TripId",
                schema: "logistics",
                table: "FareOffers",
                column: "TripId");

            migrationBuilder.CreateIndex(
                name: "IX_HandlingEvents_ActorId",
                schema: "logistics",
                table: "HandlingEvents",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_HandlingEvents_OrderLineId_AtUtc_Id",
                schema: "logistics",
                table: "HandlingEvents",
                columns: new[] { "OrderLineId", "AtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_HandlingEvents_OrderLineId_Kind",
                schema: "logistics",
                table: "HandlingEvents",
                columns: new[] { "OrderLineId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HandlingEvents_ProfileId",
                schema: "logistics",
                table: "HandlingEvents",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_Providers_CooperativeId_Kind_Name",
                schema: "logistics",
                table: "Providers",
                columns: new[] { "CooperativeId", "Kind", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProviderStaff_UserId_ProviderId",
                schema: "logistics",
                table: "ProviderStaff",
                columns: new[] { "UserId", "ProviderId" });

            migrationBuilder.CreateIndex(
                name: "IX_Samples_SessionId_CapturedAtUtc_Id",
                schema: "tracking",
                table: "Samples",
                columns: new[] { "SessionId", "CapturedAtUtc", "Id" },
                descending: new[] { false, true, false })
                .Annotation("SqlServer:Include", new[] { "Latitude", "Longitude", "AccuracyM", "ReceivedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Samples_SessionId_SampleId",
                schema: "tracking",
                table: "Samples",
                columns: new[] { "SessionId", "SampleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_DriverId",
                schema: "tracking",
                table: "Sessions",
                column: "DriverId");

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_TripId",
                schema: "tracking",
                table: "Sessions",
                column: "TripId",
                unique: true,
                filter: "[EndedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_TripId_DriverAssignmentRevision_StartedAtUtc",
                schema: "tracking",
                table: "Sessions",
                columns: new[] { "TripId", "DriverAssignmentRevision", "StartedAtUtc" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_StorageProfiles_CropId",
                schema: "logistics",
                table: "StorageProfiles",
                column: "CropId");

            migrationBuilder.CreateIndex(
                name: "IX_StorageProfiles_ProviderId_ProfileCode_Revision",
                schema: "logistics",
                table: "StorageProfiles",
                columns: new[] { "ProviderId", "ProfileCode", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StorageProfiles_ProviderId_ProviderKind",
                schema: "logistics",
                table: "StorageProfiles",
                columns: new[] { "ProviderId", "ProviderKind" });

            migrationBuilder.CreateIndex(
                name: "IX_StorageReservations_BayDayId_State_OrderLineId",
                schema: "logistics",
                table: "StorageReservations",
                columns: new[] { "BayDayId", "State", "OrderLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_StorageReservations_OrderLineId_BayDayId",
                schema: "logistics",
                table: "StorageReservations",
                columns: new[] { "OrderLineId", "BayDayId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StorageReservations_ProfileId",
                schema: "logistics",
                table: "StorageReservations",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_TripReservations_FareOfferId_TripId",
                schema: "logistics",
                table: "TripReservations",
                columns: new[] { "FareOfferId", "TripId" });

            migrationBuilder.CreateIndex(
                name: "IX_TripReservations_OrderLineId",
                schema: "logistics",
                table: "TripReservations",
                column: "OrderLineId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TripReservations_TripId_State_OrderLineId",
                schema: "logistics",
                table: "TripReservations",
                columns: new[] { "TripId", "State", "OrderLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_CoordinatorId_Status_Id",
                schema: "logistics",
                table: "Trips",
                columns: new[] { "CoordinatorId", "Status", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_Destination_Status_DeliverFromUtc",
                schema: "logistics",
                table: "Trips",
                columns: new[] { "Destination", "Status", "DeliverFromUtc" })
                .Annotation("SqlServer:Include", new[] { "PickupFromUtc", "PickupToUtc", "DeliverToUtc", "MaxGrossG", "UsedGrossG", "MaxCrates", "UsedCrates", "FareBudgetBdt", "CommittedFareBdt" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_DriverId_Status_Id",
                schema: "logistics",
                table: "Trips",
                columns: new[] { "DriverId", "Status", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_VehicleId",
                schema: "logistics",
                table: "Trips",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ProviderId_ProviderKind",
                schema: "logistics",
                table: "Vehicles",
                columns: new[] { "ProviderId", "ProviderKind" });

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ProviderId_Registration",
                schema: "logistics",
                table: "Vehicles",
                columns: new[] { "ProviderId", "Registration" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HandlingEvents",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "ProviderStaff",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "Samples",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "StorageReservations",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "TripReservations",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "Sessions",
                schema: "tracking");

            migrationBuilder.DropTable(
                name: "BayDays",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "FareOffers",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "Bays",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "StorageProfiles",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "Trips",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "Vehicles",
                schema: "logistics");

            migrationBuilder.DropTable(
                name: "Providers",
                schema: "logistics");
        }
    }
}
