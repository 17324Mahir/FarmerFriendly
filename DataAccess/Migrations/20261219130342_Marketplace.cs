using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarvestBridge.DAL.Migrations
{
    /// <inheritdoc />
    public partial class Marketplace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "market");

            migrationBuilder.CreateTable(
                name: "Crops",
                schema: "market",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Crops", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Grades",
                schema: "market",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CropId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Grades", x => x.Id);
                    table.UniqueConstraint("AK_Grades_CropId_Id", x => new { x.CropId, x.Id });
                    table.ForeignKey(
                        name: "FK_Grades_Crops_CropId",
                        column: x => x.CropId,
                        principalSchema: "market",
                        principalTable: "Crops",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Lots",
                schema: "market",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CooperativeId = table.Column<int>(type: "int", nullable: false),
                    FarmerId = table.Column<int>(type: "int", nullable: false),
                    CropId = table.Column<long>(type: "bigint", nullable: false),
                    GradeId = table.Column<long>(type: "bigint", nullable: false),
                    AvailableG = table.Column<long>(type: "bigint", nullable: false),
                    PricePerKg = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PaymentTerm = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    AdvancePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    PickupPoint = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    PickupStartUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    PickupEndUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    PackingDetails = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: true),
                    PublicationState = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    OfferRevision = table.Column<int>(type: "int", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Lots", x => x.Id);
                    table.CheckConstraint("CK_Lots_AvailableG", "[AvailableG] >= 0");
                    table.CheckConstraint("CK_Lots_OfferRevision", "[OfferRevision] > 0");
                    table.CheckConstraint("CK_Lots_PaymentTerm", "([PaymentTerm] = 'ProduceAdvance' AND [AdvancePercent] IS NOT NULL AND [AdvancePercent] > 0 AND [AdvancePercent] <= 100) OR ([PaymentTerm] IN ('CashOnDelivery','FreightOnlyAdvance') AND [AdvancePercent] IS NULL)");
                    table.CheckConstraint("CK_Lots_PickupPoint", "LTRIM(RTRIM([PickupPoint])) <> ''");
                    table.CheckConstraint("CK_Lots_PickupWindow", "[PickupStartUtc] < [PickupEndUtc]");
                    table.CheckConstraint("CK_Lots_PricePerKg", "[PricePerKg] >= 0");
                    table.CheckConstraint("CK_Lots_PublicationState", "[PublicationState] IN ('Published','Withdrawn')");
                    table.ForeignKey(
                        name: "FK_Lots_Cooperatives_CooperativeId",
                        column: x => x.CooperativeId,
                        principalSchema: "identity",
                        principalTable: "Cooperatives",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Lots_Grades_CropId_GradeId",
                        columns: x => new { x.CropId, x.GradeId },
                        principalSchema: "market",
                        principalTable: "Grades",
                        principalColumns: new[] { "CropId", "Id" });
                    table.ForeignKey(
                        name: "FK_Lots_Users_FarmerId",
                        column: x => x.FarmerId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Requests",
                schema: "market",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CooperativeId = table.Column<int>(type: "int", nullable: false),
                    BuyerId = table.Column<int>(type: "int", nullable: false),
                    AssignedCoordinatorId = table.Column<int>(type: "int", nullable: true),
                    CropId = table.Column<long>(type: "bigint", nullable: false),
                    GradeId = table.Column<long>(type: "bigint", nullable: false),
                    RequestedG = table.Column<long>(type: "bigint", nullable: false),
                    Destination = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    DeliveryStartUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    DeliveryEndUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    StorageFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    StorageUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Requests", x => x.Id);
                    table.CheckConstraint("CK_Requests_DeliveryWindow", "[DeliveryStartUtc] < [DeliveryEndUtc]");
                    table.CheckConstraint("CK_Requests_Destination", "LTRIM(RTRIM([Destination])) <> ''");
                    table.CheckConstraint("CK_Requests_RequestedG", "[RequestedG] > 0");
                    table.CheckConstraint("CK_Requests_Revision", "[Revision] > 0");
                    table.CheckConstraint("CK_Requests_Status", "[Status] IN ('Open','Fulfilled','Cancelled')");
                    table.CheckConstraint("CK_Requests_StorageWindow", "([StorageFrom] IS NULL AND [StorageUntil] IS NULL) OR ([StorageFrom] IS NOT NULL AND [StorageUntil] IS NOT NULL AND [StorageFrom] < [StorageUntil])");
                    table.ForeignKey(
                        name: "FK_Requests_Cooperatives_CooperativeId",
                        column: x => x.CooperativeId,
                        principalSchema: "identity",
                        principalTable: "Cooperatives",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Requests_Grades_CropId_GradeId",
                        columns: x => new { x.CropId, x.GradeId },
                        principalSchema: "market",
                        principalTable: "Grades",
                        principalColumns: new[] { "CropId", "Id" });
                    table.ForeignKey(
                        name: "FK_Requests_Users_AssignedCoordinatorId",
                        column: x => x.AssignedCoordinatorId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Requests_Users_BuyerId",
                        column: x => x.BuyerId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LotAllocations",
                schema: "market",
                columns: table => new
                {
                    OrderLineId = table.Column<long>(type: "bigint", nullable: false),
                    LotId = table.Column<long>(type: "bigint", nullable: false),
                    AllocatedG = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LotAllocations", x => x.OrderLineId);
                    table.CheckConstraint("CK_LotAllocations_AllocatedG", "[AllocatedG] > 0");
                    table.CheckConstraint("CK_LotAllocations_State", "[State] IN ('Reserved','Collected','Released','Returned')");
                    table.ForeignKey(
                        name: "FK_LotAllocations_Lots_LotId",
                        column: x => x.LotId,
                        principalSchema: "market",
                        principalTable: "Lots",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LotAllocations_OrderLines_OrderLineId",
                        column: x => x.OrderLineId,
                        principalSchema: "sales",
                        principalTable: "OrderLines",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RequestLotRefs",
                schema: "market",
                columns: table => new
                {
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    LotId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestLotRefs", x => new { x.RequestId, x.LotId });
                    table.ForeignKey(
                        name: "FK_RequestLotRefs_Lots_LotId",
                        column: x => x.LotId,
                        principalSchema: "market",
                        principalTable: "Lots",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RequestLotRefs_Requests_RequestId",
                        column: x => x.RequestId,
                        principalSchema: "market",
                        principalTable: "Requests",
                        principalColumn: "Id");
                });

            migrationBuilder.InsertData(
                schema: "market",
                table: "Crops",
                columns: new[] { "Id", "IsActive", "Name" },
                values: new object[] { 1L, true, "Tomatoes" });

            migrationBuilder.InsertData(
                schema: "market",
                table: "Grades",
                columns: new[] { "Id", "Code", "CropId", "IsActive" },
                values: new object[] { 2L, "A", 1L, true });

            migrationBuilder.CreateIndex(
                name: "IX_QuoteLines_CropId_GradeId",
                schema: "sales",
                table: "QuoteLines",
                columns: new[] { "CropId", "GradeId" });

            migrationBuilder.CreateIndex(
                name: "IX_Crops_Name",
                schema: "market",
                table: "Crops",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Grades_CropId_Code",
                schema: "market",
                table: "Grades",
                columns: new[] { "CropId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LotAllocations_LotId_State_OrderLineId",
                schema: "market",
                table: "LotAllocations",
                columns: new[] { "LotId", "State", "OrderLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_Lots_CooperativeId_CropId_GradeId_PickupStartUtc_Id",
                schema: "market",
                table: "Lots",
                columns: new[] { "CooperativeId", "CropId", "GradeId", "PickupStartUtc", "Id" },
                filter: "[PublicationState] = 'Published' AND [AvailableG] > 0")
                .Annotation("SqlServer:Include", new[] { "PickupEndUtc", "AvailableG", "PricePerKg", "PaymentTerm" });

            migrationBuilder.CreateIndex(
                name: "IX_Lots_CropId_GradeId",
                schema: "market",
                table: "Lots",
                columns: new[] { "CropId", "GradeId" });

            migrationBuilder.CreateIndex(
                name: "IX_Lots_FarmerId_Id",
                schema: "market",
                table: "Lots",
                columns: new[] { "FarmerId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestLotRefs_LotId_RequestId",
                schema: "market",
                table: "RequestLotRefs",
                columns: new[] { "LotId", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_AssignedCoordinatorId",
                schema: "market",
                table: "Requests",
                column: "AssignedCoordinatorId");

            migrationBuilder.CreateIndex(
                name: "IX_Requests_BuyerId_Status_Id",
                schema: "market",
                table: "Requests",
                columns: new[] { "BuyerId", "Status", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_CooperativeId_Status_AssignedCoordinatorId_Id",
                schema: "market",
                table: "Requests",
                columns: new[] { "CooperativeId", "Status", "AssignedCoordinatorId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_CropId_GradeId",
                schema: "market",
                table: "Requests",
                columns: new[] { "CropId", "GradeId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_Requests_RequestId",
                schema: "sales",
                table: "Orders",
                column: "RequestId",
                principalSchema: "market",
                principalTable: "Requests",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PlanRequests_Requests_RequestId",
                schema: "sales",
                table: "PlanRequests",
                column: "RequestId",
                principalSchema: "market",
                principalTable: "Requests",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_QuoteLines_Grades_CropId_GradeId",
                schema: "sales",
                table: "QuoteLines",
                columns: new[] { "CropId", "GradeId" },
                principalSchema: "market",
                principalTable: "Grades",
                principalColumns: new[] { "CropId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_QuoteLines_Lots_LotId",
                schema: "sales",
                table: "QuoteLines",
                column: "LotId",
                principalSchema: "market",
                principalTable: "Lots",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Orders_Requests_RequestId",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropForeignKey(
                name: "FK_PlanRequests_Requests_RequestId",
                schema: "sales",
                table: "PlanRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_QuoteLines_Grades_CropId_GradeId",
                schema: "sales",
                table: "QuoteLines");

            migrationBuilder.DropForeignKey(
                name: "FK_QuoteLines_Lots_LotId",
                schema: "sales",
                table: "QuoteLines");

            migrationBuilder.DropTable(
                name: "LotAllocations",
                schema: "market");

            migrationBuilder.DropTable(
                name: "RequestLotRefs",
                schema: "market");

            migrationBuilder.DropTable(
                name: "Lots",
                schema: "market");

            migrationBuilder.DropTable(
                name: "Requests",
                schema: "market");

            migrationBuilder.DropTable(
                name: "Grades",
                schema: "market");

            migrationBuilder.DropTable(
                name: "Crops",
                schema: "market");

            migrationBuilder.DropIndex(
                name: "IX_QuoteLines_CropId_GradeId",
                schema: "sales",
                table: "QuoteLines");
        }
    }
}
