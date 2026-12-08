using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarvestBridge.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReceiptLine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReceiptLines",
                schema: "settlement",
                columns: table => new
                {
                    ReceiptId = table.Column<long>(type: "bigint", nullable: false),
                    OrderLineId = table.Column<long>(type: "bigint", nullable: false),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    FarmLabel = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    DispatchedG = table.Column<long>(type: "bigint", nullable: false),
                    DeliveredG = table.Column<long>(type: "bigint", nullable: false),
                    AcceptedG = table.Column<long>(type: "bigint", nullable: false),
                    DiscrepancyNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PricePerKg = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AcceptedValue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    FreightShare = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    StorageShare = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AdvancePaidAtIssue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptLines", x => new { x.ReceiptId, x.OrderLineId });
                    table.CheckConstraint("CK_ReceiptLines_NonNegative", "[PricePerKg] >= 0 AND [AcceptedValue] >= 0 AND [FreightShare] >= 0 AND [StorageShare] >= 0 AND [AdvancePaidAtIssue] >= 0");
                    table.CheckConstraint("CK_ReceiptLines_Note", "([DeliveredG] = [DispatchedG] AND [AcceptedG] = [DeliveredG]) OR LEN([DiscrepancyNote]) > 0");
                    table.CheckConstraint("CK_ReceiptLines_Quantities", "[AcceptedG] >= 0 AND [AcceptedG] <= [DeliveredG] AND [DeliveredG] <= [DispatchedG]");
                    table.ForeignKey(
                        name: "FK_ReceiptLines_Receipts_OrderId_ReceiptId",
                        columns: x => new { x.OrderId, x.ReceiptId },
                        principalSchema: "settlement",
                        principalTable: "Receipts",
                        principalColumns: new[] { "OrderId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptLines_OrderId_ReceiptId",
                schema: "settlement",
                table: "ReceiptLines",
                columns: new[] { "OrderId", "ReceiptId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptLines_OrderLineId",
                schema: "settlement",
                table: "ReceiptLines",
                column: "OrderLineId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReceiptLines",
                schema: "settlement");
        }
    }
}
