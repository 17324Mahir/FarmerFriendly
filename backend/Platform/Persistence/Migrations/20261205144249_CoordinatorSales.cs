using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarvestBridge.Api.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoordinatorSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sales");

            migrationBuilder.CreateTable(
                name: "CommandResults",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CooperativeId = table.Column<int>(type: "int", nullable: false),
                    SubmissionKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<int>(type: "int", nullable: false),
                    Operation = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    TargetId = table.Column<long>(type: "bigint", nullable: true),
                    RequestHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CommittedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommandResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommandResults_Cooperatives_CooperativeId",
                        column: x => x.CooperativeId,
                        principalSchema: "identity",
                        principalTable: "Cooperatives",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CommandResults_Users_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Plans",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CooperativeId = table.Column<int>(type: "int", nullable: false),
                    CoordinatorId = table.Column<int>(type: "int", nullable: false),
                    TripId = table.Column<long>(type: "bigint", nullable: false),
                    Round = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ConfirmedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plans", x => x.Id);
                    table.CheckConstraint("CK_Plans_Round", "[Round] >= 0");
                    table.CheckConstraint("CK_Plans_State", "[State] IN ('Draft','Quoted','Confirmed','CancelPending','Cancelled','Completed')");
                    table.ForeignKey(
                        name: "FK_Plans_Cooperatives_CooperativeId",
                        column: x => x.CooperativeId,
                        principalSchema: "identity",
                        principalTable: "Cooperatives",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Plans_Users_CoordinatorId",
                        column: x => x.CoordinatorId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PlanRequests",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PlanId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanRequests", x => x.Id);
                    table.UniqueConstraint("AK_PlanRequests_Id_PlanId_RequestId", x => new { x.Id, x.PlanId, x.RequestId });
                    table.ForeignKey(
                        name: "FK_PlanRequests_Plans_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "sales",
                        principalTable: "Plans",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "QuoteVersions",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PlanRequestId = table.Column<long>(type: "bigint", nullable: false),
                    Round = table.Column<int>(type: "int", nullable: false),
                    RequestRevision = table.Column<int>(type: "int", nullable: false),
                    TripId = table.Column<long>(type: "bigint", nullable: false),
                    FareOfferId = table.Column<long>(type: "bigint", nullable: false),
                    BuyerId = table.Column<int>(type: "int", nullable: false),
                    Destination = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    DeliveryStartUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DeliveryEndUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    TripDestination = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    PickupFromUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    PickupToUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DeliverFromUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DeliverToUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    IssuedBy = table.Column<int>(type: "int", nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteVersions", x => x.Id);
                    table.UniqueConstraint("AK_QuoteVersions_Id_PlanRequestId", x => new { x.Id, x.PlanRequestId });
                    table.CheckConstraint("CK_QuoteVersions_Revisions", "[Round] > 0 AND [RequestRevision] > 0");
                    table.CheckConstraint("CK_QuoteVersions_Windows", "[DeliveryStartUtc] < [DeliveryEndUtc] AND [PickupFromUtc] < [PickupToUtc] AND [DeliverFromUtc] < [DeliverToUtc]");
                    table.ForeignKey(
                        name: "FK_QuoteVersions_PlanRequests_PlanRequestId",
                        column: x => x.PlanRequestId,
                        principalSchema: "sales",
                        principalTable: "PlanRequests",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_QuoteVersions_Users_BuyerId",
                        column: x => x.BuyerId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_QuoteVersions_Users_IssuedBy",
                        column: x => x.IssuedBy,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "QuoteAcceptances",
                schema: "sales",
                columns: table => new
                {
                    QuoteVersionId = table.Column<long>(type: "bigint", nullable: false),
                    AcceptedBy = table.Column<int>(type: "int", nullable: false),
                    AcceptedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteAcceptances", x => x.QuoteVersionId);
                    table.ForeignKey(
                        name: "FK_QuoteAcceptances_QuoteVersions_QuoteVersionId",
                        column: x => x.QuoteVersionId,
                        principalSchema: "sales",
                        principalTable: "QuoteVersions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_QuoteAcceptances_Users_AcceptedBy",
                        column: x => x.AcceptedBy,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "QuoteLines",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuoteVersionId = table.Column<long>(type: "bigint", nullable: false),
                    LotId = table.Column<long>(type: "bigint", nullable: false),
                    OfferRevision = table.Column<int>(type: "int", nullable: false),
                    FarmerId = table.Column<int>(type: "int", nullable: false),
                    FarmLabel = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    CropId = table.Column<long>(type: "bigint", nullable: false),
                    GradeId = table.Column<long>(type: "bigint", nullable: false),
                    PickupPoint = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    PickupStartUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    PickupEndUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    PackingDetails = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: true),
                    NetG = table.Column<long>(type: "bigint", nullable: false),
                    GrossG = table.Column<long>(type: "bigint", nullable: false),
                    Crates = table.Column<int>(type: "int", nullable: false),
                    PricePerKgBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    TermCode = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    ProduceAdvancePct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    ProduceValueBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    FreightShareBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    StorageFeeBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AdvanceDueBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteLines", x => x.Id);
                    table.UniqueConstraint("AK_QuoteLines_QuoteVersionId_Id", x => new { x.QuoteVersionId, x.Id });
                    table.CheckConstraint("CK_QuoteLines_Load", "[NetG] > 0 AND [GrossG] >= [NetG] AND [Crates] > 0 AND [OfferRevision] > 0");
                    table.CheckConstraint("CK_QuoteLines_Term", "([TermCode]='ProduceAdvance' AND [ProduceAdvancePct] IS NOT NULL AND [ProduceAdvancePct] > 0 AND [ProduceAdvancePct] <= 100) OR ([TermCode] IN ('CashOnDelivery','FreightOnlyAdvance') AND [ProduceAdvancePct] IS NULL)");
                    table.CheckConstraint("CK_QuoteLines_Value", "[PricePerKgBdt] >= 0 AND [ProduceValueBdt] >= 0 AND [FreightShareBdt] >= 0 AND [StorageFeeBdt] >= 0 AND [AdvanceDueBdt] >= 0");
                    table.CheckConstraint("CK_QuoteLines_Window", "[PickupStartUtc] < [PickupEndUtc]");
                    table.ForeignKey(
                        name: "FK_QuoteLines_QuoteVersions_QuoteVersionId",
                        column: x => x.QuoteVersionId,
                        principalSchema: "sales",
                        principalTable: "QuoteVersions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_QuoteLines_Users_FarmerId",
                        column: x => x.FarmerId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Orders",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PlanId = table.Column<long>(type: "bigint", nullable: false),
                    PlanRequestId = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    QuoteVersionId = table.Column<long>(type: "bigint", nullable: false),
                    BuyerId = table.Column<int>(type: "int", nullable: false),
                    ConfirmedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Orders", x => x.Id);
                    table.UniqueConstraint("AK_Orders_Id_QuoteVersionId", x => new { x.Id, x.QuoteVersionId });
                    table.ForeignKey(
                        name: "FK_Orders_PlanRequests_PlanRequestId_PlanId_RequestId",
                        columns: x => new { x.PlanRequestId, x.PlanId, x.RequestId },
                        principalSchema: "sales",
                        principalTable: "PlanRequests",
                        principalColumns: new[] { "Id", "PlanId", "RequestId" });
                    table.ForeignKey(
                        name: "FK_Orders_Plans_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "sales",
                        principalTable: "Plans",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Orders_QuoteAcceptances_QuoteVersionId",
                        column: x => x.QuoteVersionId,
                        principalSchema: "sales",
                        principalTable: "QuoteAcceptances",
                        principalColumn: "QuoteVersionId");
                    table.ForeignKey(
                        name: "FK_Orders_QuoteVersions_QuoteVersionId_PlanRequestId",
                        columns: x => new { x.QuoteVersionId, x.PlanRequestId },
                        principalSchema: "sales",
                        principalTable: "QuoteVersions",
                        principalColumns: new[] { "Id", "PlanRequestId" });
                    table.ForeignKey(
                        name: "FK_Orders_Users_BuyerId",
                        column: x => x.BuyerId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "QuoteStorageDays",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuoteLineId = table.Column<long>(type: "bigint", nullable: false),
                    BayDayId = table.Column<long>(type: "bigint", nullable: false),
                    BayId = table.Column<long>(type: "bigint", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    ProfileId = table.Column<long>(type: "bigint", nullable: false),
                    ProfileRevision = table.Column<int>(type: "int", nullable: false),
                    GrossG = table.Column<long>(type: "bigint", nullable: false),
                    Crates = table.Column<int>(type: "int", nullable: false),
                    FeeBdt = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteStorageDays", x => x.Id);
                    table.CheckConstraint("CK_QuoteStorageDays_Load", "[GrossG] > 0 AND [Crates] > 0 AND [FeeBdt] >= 0 AND [ProfileRevision] > 0");
                    table.ForeignKey(
                        name: "FK_QuoteStorageDays_QuoteLines_QuoteLineId",
                        column: x => x.QuoteLineId,
                        principalSchema: "sales",
                        principalTable: "QuoteLines",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OrderLines",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    QuoteVersionId = table.Column<long>(type: "bigint", nullable: false),
                    QuoteLineId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderLines_Orders_OrderId_QuoteVersionId",
                        columns: x => new { x.OrderId, x.QuoteVersionId },
                        principalSchema: "sales",
                        principalTable: "Orders",
                        principalColumns: new[] { "Id", "QuoteVersionId" });
                    table.ForeignKey(
                        name: "FK_OrderLines_QuoteLines_QuoteVersionId_QuoteLineId",
                        columns: x => new { x.QuoteVersionId, x.QuoteLineId },
                        principalSchema: "sales",
                        principalTable: "QuoteLines",
                        principalColumns: new[] { "QuoteVersionId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PlanEvents",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PlanId = table.Column<long>(type: "bigint", nullable: false),
                    ActorId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    AtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Action = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: true),
                    EvidenceOrderLineId = table.Column<long>(type: "bigint", nullable: true),
                    EvidenceKind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanEvents_OrderLines_EvidenceOrderLineId",
                        column: x => x.EvidenceOrderLineId,
                        principalSchema: "sales",
                        principalTable: "OrderLines",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PlanEvents_Plans_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "sales",
                        principalTable: "Plans",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PlanEvents_Users_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommandResults_ActorId",
                schema: "sales",
                table: "CommandResults",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_CommandResults_CooperativeId_SubmissionKey",
                schema: "sales",
                table: "CommandResults",
                columns: new[] { "CooperativeId", "SubmissionKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderLines_OrderId_Id",
                schema: "sales",
                table: "OrderLines",
                columns: new[] { "OrderId", "Id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderLines_OrderId_QuoteVersionId",
                schema: "sales",
                table: "OrderLines",
                columns: new[] { "OrderId", "QuoteVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderLines_QuoteLineId",
                schema: "sales",
                table: "OrderLines",
                column: "QuoteLineId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderLines_QuoteVersionId_QuoteLineId",
                schema: "sales",
                table: "OrderLines",
                columns: new[] { "QuoteVersionId", "QuoteLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_BuyerId_ConfirmedAtUtc_Id",
                schema: "sales",
                table: "Orders",
                columns: new[] { "BuyerId", "ConfirmedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_PlanId_Id",
                schema: "sales",
                table: "Orders",
                columns: new[] { "PlanId", "Id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_PlanRequestId_PlanId_RequestId",
                schema: "sales",
                table: "Orders",
                columns: new[] { "PlanRequestId", "PlanId", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_QuoteVersionId",
                schema: "sales",
                table: "Orders",
                column: "QuoteVersionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_QuoteVersionId_PlanRequestId",
                schema: "sales",
                table: "Orders",
                columns: new[] { "QuoteVersionId", "PlanRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_RequestId",
                schema: "sales",
                table: "Orders",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanEvents_ActorId",
                schema: "sales",
                table: "PlanEvents",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanEvents_EvidenceOrderLineId",
                schema: "sales",
                table: "PlanEvents",
                column: "EvidenceOrderLineId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanEvents_PlanId_AtUtc_Id",
                schema: "sales",
                table: "PlanEvents",
                columns: new[] { "PlanId", "AtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanRequests_PlanId_RequestId",
                schema: "sales",
                table: "PlanRequests",
                columns: new[] { "PlanId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanRequests_RequestId",
                schema: "sales",
                table: "PlanRequests",
                column: "RequestId",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Plans_CooperativeId",
                schema: "sales",
                table: "Plans",
                column: "CooperativeId");

            migrationBuilder.CreateIndex(
                name: "IX_Plans_CoordinatorId_State_Id",
                schema: "sales",
                table: "Plans",
                columns: new[] { "CoordinatorId", "State", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Plans_TripId_State_Id",
                schema: "sales",
                table: "Plans",
                columns: new[] { "TripId", "State", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_QuoteAcceptances_AcceptedBy",
                schema: "sales",
                table: "QuoteAcceptances",
                column: "AcceptedBy");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteLines_FarmerId",
                schema: "sales",
                table: "QuoteLines",
                column: "FarmerId");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteLines_LotId_QuoteVersionId",
                schema: "sales",
                table: "QuoteLines",
                columns: new[] { "LotId", "QuoteVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_QuoteLines_QuoteVersionId_LotId",
                schema: "sales",
                table: "QuoteLines",
                columns: new[] { "QuoteVersionId", "LotId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuoteStorageDays_QuoteLineId_BayDayId",
                schema: "sales",
                table: "QuoteStorageDays",
                columns: new[] { "QuoteLineId", "BayDayId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuoteStorageDays_QuoteLineId_Date",
                schema: "sales",
                table: "QuoteStorageDays",
                columns: new[] { "QuoteLineId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuoteVersions_BuyerId",
                schema: "sales",
                table: "QuoteVersions",
                column: "BuyerId");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteVersions_IssuedBy",
                schema: "sales",
                table: "QuoteVersions",
                column: "IssuedBy");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteVersions_PlanRequestId_Round",
                schema: "sales",
                table: "QuoteVersions",
                columns: new[] { "PlanRequestId", "Round" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommandResults",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "PlanEvents",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "QuoteStorageDays",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "OrderLines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "Orders",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "QuoteLines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "QuoteAcceptances",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "QuoteVersions",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "PlanRequests",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "Plans",
                schema: "sales");
        }
    }
}
