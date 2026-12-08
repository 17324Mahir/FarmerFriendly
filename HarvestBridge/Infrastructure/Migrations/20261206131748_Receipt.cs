using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarvestBridge.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Receipt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Receipts",
                schema: "settlement",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    IssuedBy = table.Column<int>(type: "int", nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ProduceTotal = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    FreightTotal = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    StorageTotal = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InvoiceTotal = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    NetPaidAtIssue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    DueAtIssue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    CreditAtIssue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Receipts", x => x.Id);
                    table.UniqueConstraint("AK_Receipts_OrderId_Id", x => new { x.OrderId, x.Id });
                    table.CheckConstraint("CK_Receipts_Balance", "[DueAtIssue] - [CreditAtIssue] = [InvoiceTotal] - [NetPaidAtIssue]");
                    table.CheckConstraint("CK_Receipts_DueOrCredit", "[DueAtIssue] = 0 OR [CreditAtIssue] = 0");
                    table.CheckConstraint("CK_Receipts_Invoice", "[InvoiceTotal] = [ProduceTotal] + [FreightTotal] + [StorageTotal]");
                    table.CheckConstraint("CK_Receipts_NonNegative", "[ProduceTotal] >= 0 AND [FreightTotal] >= 0 AND [StorageTotal] >= 0 AND [InvoiceTotal] >= 0 AND [NetPaidAtIssue] >= 0 AND [DueAtIssue] >= 0 AND [CreditAtIssue] >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_OrderId",
                schema: "settlement",
                table: "Receipts",
                column: "OrderId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Receipts",
                schema: "settlement");
        }
    }
}
