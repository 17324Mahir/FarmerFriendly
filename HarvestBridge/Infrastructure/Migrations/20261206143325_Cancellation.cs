using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarvestBridge.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Cancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Cancellations",
                schema: "settlement",
                columns: table => new
                {
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RecordedBy = table.Column<int>(type: "int", nullable: false),
                    RefundableAtCancellation = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cancellations", x => x.OrderId);
                    table.CheckConstraint("CK_Cancellations_Refundable", "[RefundableAtCancellation] >= 0");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Cancellations",
                schema: "settlement");
        }
    }
}
