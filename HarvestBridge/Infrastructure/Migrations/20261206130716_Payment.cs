using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarvestBridge.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Payment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "settlement");

            migrationBuilder.CreateTable(
                name: "Payments",
                schema: "settlement",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CooperativeId = table.Column<int>(type: "int", nullable: false),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    OrderLineId = table.Column<long>(type: "bigint", nullable: true),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Method = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RecordedBy = table.Column<int>(type: "int", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.Id);
                    table.CheckConstraint("CK_Payments_Amount_Positive", "[Amount] > 0");
                    table.CheckConstraint("CK_Payments_Kind_Line", "([Kind] = 'Advance' AND [OrderLineId] IS NOT NULL) OR ([Kind] IN ('Delivery','Refund') AND [OrderLineId] IS NULL)");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_CooperativeId_Reference",
                schema: "settlement",
                table: "Payments",
                columns: new[] { "CooperativeId", "Reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_OrderId_Kind_OrderLineId",
                schema: "settlement",
                table: "Payments",
                columns: new[] { "OrderId", "Kind", "OrderLineId" })
                .Annotation("SqlServer:Include", new[] { "Amount" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Payments",
                schema: "settlement");
        }
    }
}
