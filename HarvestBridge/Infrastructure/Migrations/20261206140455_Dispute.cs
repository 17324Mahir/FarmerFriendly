using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarvestBridge.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Dispute : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Disputes",
                schema: "settlement",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceiptId = table.Column<long>(type: "bigint", nullable: false),
                    OrderLineId = table.Column<long>(type: "bigint", nullable: false),
                    OpenedBy = table.Column<int>(type: "int", nullable: false),
                    OpenedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    Resolution = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ResolvedBy = table.Column<int>(type: "int", nullable: true),
                    ResolvedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Disputes", x => x.Id);
                    table.CheckConstraint("CK_Disputes_Reason", "LEN([Reason]) > 0");
                    table.CheckConstraint("CK_Disputes_Resolution", "([Status] = 'Open' AND [Resolution] IS NULL AND [ResolvedBy] IS NULL AND [ResolvedAtUtc] IS NULL) OR ([Status] = 'Resolved' AND LEN([Resolution]) > 0 AND [ResolvedBy] IS NOT NULL AND [ResolvedAtUtc] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Disputes_ReceiptLines_ReceiptId_OrderLineId",
                        columns: x => new { x.ReceiptId, x.OrderLineId },
                        principalSchema: "settlement",
                        principalTable: "ReceiptLines",
                        principalColumns: new[] { "ReceiptId", "OrderLineId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_ReceiptId_OrderLineId",
                schema: "settlement",
                table: "Disputes",
                columns: new[] { "ReceiptId", "OrderLineId" },
                unique: true,
                filter: "[Status] = 'Open'");

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_Status_OpenedAtUtc_Id",
                schema: "settlement",
                table: "Disputes",
                columns: new[] { "Status", "OpenedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Disputes",
                schema: "settlement");
        }
    }
}
