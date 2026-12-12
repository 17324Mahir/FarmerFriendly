using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HarvestBridge.Api.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Settlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OrderLines_OrderId_Id",
                schema: "sales",
                table: "OrderLines");

            migrationBuilder.EnsureSchema(
                name: "settlement");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_OrderLines_OrderId_Id",
                schema: "sales",
                table: "OrderLines",
                columns: new[] { "OrderId", "Id" });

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
                    table.CheckConstraint("CK_Cancellations_Reason", "[Reason] IS NOT NULL AND LEN(TRIM([Reason])) > 0");
                    table.CheckConstraint("CK_Cancellations_Refundable", "[RefundableAtCancellation] >= 0");
                    table.ForeignKey(
                        name: "FK_Cancellations_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "sales",
                        principalTable: "Orders",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Cancellations_Users_RecordedBy",
                        column: x => x.RecordedBy,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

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
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedBy = table.Column<int>(type: "int", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.Id);
                    table.CheckConstraint("CK_Payments_Amount_Positive", "[Amount] > 0");
                    table.CheckConstraint("CK_Payments_Kind_Line", "([Kind] = 'Advance' AND [OrderLineId] IS NOT NULL) OR ([Kind] IN ('Delivery','Refund') AND [OrderLineId] IS NULL)");
                    table.CheckConstraint("CK_Payments_Method", "[Method] IN ('Cash','Transfer')");
                    table.CheckConstraint("CK_Payments_Reference", "[Reference] IS NOT NULL AND LEN(TRIM([Reference])) > 0");
                    table.ForeignKey(
                        name: "FK_Payments_Cooperatives_CooperativeId",
                        column: x => x.CooperativeId,
                        principalSchema: "identity",
                        principalTable: "Cooperatives",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Payments_OrderLines_OrderId_OrderLineId",
                        columns: x => new { x.OrderId, x.OrderLineId },
                        principalSchema: "sales",
                        principalTable: "OrderLines",
                        principalColumns: new[] { "OrderId", "Id" });
                    table.ForeignKey(
                        name: "FK_Payments_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "sales",
                        principalTable: "Orders",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Payments_Users_RecordedBy",
                        column: x => x.RecordedBy,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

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
                    table.ForeignKey(
                        name: "FK_Receipts_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "sales",
                        principalTable: "Orders",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Receipts_Users_IssuedBy",
                        column: x => x.IssuedBy,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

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
                    table.CheckConstraint("CK_ReceiptLines_Note", "([DeliveredG] = [DispatchedG] AND [AcceptedG] = [DeliveredG]) OR ([DiscrepancyNote] IS NOT NULL AND LEN(TRIM([DiscrepancyNote])) > 0)");
                    table.CheckConstraint("CK_ReceiptLines_Quantities", "[AcceptedG] >= 0 AND [AcceptedG] <= [DeliveredG] AND [DeliveredG] <= [DispatchedG]");
                    table.ForeignKey(
                        name: "FK_ReceiptLines_OrderLines_OrderId_OrderLineId",
                        columns: x => new { x.OrderId, x.OrderLineId },
                        principalSchema: "sales",
                        principalTable: "OrderLines",
                        principalColumns: new[] { "OrderId", "Id" });
                    table.ForeignKey(
                        name: "FK_ReceiptLines_Receipts_OrderId_ReceiptId",
                        columns: x => new { x.OrderId, x.ReceiptId },
                        principalSchema: "settlement",
                        principalTable: "Receipts",
                        principalColumns: new[] { "OrderId", "Id" });
                });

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
                    table.CheckConstraint("CK_Disputes_Reason", "[Reason] IS NOT NULL AND LEN(TRIM([Reason])) > 0");
                    table.CheckConstraint("CK_Disputes_Resolution", "([Status] = 'Open' AND [Resolution] IS NULL AND [ResolvedBy] IS NULL AND [ResolvedAtUtc] IS NULL) OR ([Status] = 'Resolved' AND [Resolution] IS NOT NULL AND LEN(TRIM([Resolution])) > 0 AND [ResolvedBy] IS NOT NULL AND [ResolvedAtUtc] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Disputes_ReceiptLines_ReceiptId_OrderLineId",
                        columns: x => new { x.ReceiptId, x.OrderLineId },
                        principalSchema: "settlement",
                        principalTable: "ReceiptLines",
                        principalColumns: new[] { "ReceiptId", "OrderLineId" });
                    table.ForeignKey(
                        name: "FK_Disputes_Users_OpenedBy",
                        column: x => x.OpenedBy,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Disputes_Users_ResolvedBy",
                        column: x => x.ResolvedBy,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Cancellations_RecordedBy",
                schema: "settlement",
                table: "Cancellations",
                column: "RecordedBy");

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_OpenedBy",
                schema: "settlement",
                table: "Disputes",
                column: "OpenedBy");

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_ReceiptId_OrderLineId",
                schema: "settlement",
                table: "Disputes",
                columns: new[] { "ReceiptId", "OrderLineId" },
                unique: true,
                filter: "[Status] = 'Open'");

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_ResolvedBy",
                schema: "settlement",
                table: "Disputes",
                column: "ResolvedBy");

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_Status_OpenedAtUtc_Id",
                schema: "settlement",
                table: "Disputes",
                columns: new[] { "Status", "OpenedAtUtc", "Id" });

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

            migrationBuilder.CreateIndex(
                name: "IX_Payments_OrderId_OrderLineId",
                schema: "settlement",
                table: "Payments",
                columns: new[] { "OrderId", "OrderLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_RecordedBy",
                schema: "settlement",
                table: "Payments",
                column: "RecordedBy");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptLines_OrderId_OrderLineId",
                schema: "settlement",
                table: "ReceiptLines",
                columns: new[] { "OrderId", "OrderLineId" });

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

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_IssuedBy",
                schema: "settlement",
                table: "Receipts",
                column: "IssuedBy");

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
                name: "Cancellations",
                schema: "settlement");

            migrationBuilder.DropTable(
                name: "Disputes",
                schema: "settlement");

            migrationBuilder.DropTable(
                name: "Payments",
                schema: "settlement");

            migrationBuilder.DropTable(
                name: "ReceiptLines",
                schema: "settlement");

            migrationBuilder.DropTable(
                name: "Receipts",
                schema: "settlement");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_OrderLines_OrderId_Id",
                schema: "sales",
                table: "OrderLines");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLines_OrderId_Id",
                schema: "sales",
                table: "OrderLines",
                columns: new[] { "OrderId", "Id" },
                unique: true);
        }
    }
}
