using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPosFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PosPriceTolerance",
                schema: "sales",
                table: "Settings",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0.01m);

            migrationBuilder.CreateTable(
                name: "PosTerminal",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    WarehouseId = table.Column<int>(type: "int", nullable: false),
                    ReceiptPrefix = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    DeviceId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    DeviceLinkedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeviceLinkedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PosTerminal", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PosSession",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PosTerminalId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    OpenedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OpeningFloat = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ClosedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CloseNotes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PosSession", x => x.Id);
                    table.CheckConstraint("CK_PosSession_Float", "[OpeningFloat] >= 0");
                    table.ForeignKey(
                        name: "FK_PosSession_PosTerminal_PosTerminalId",
                        column: x => x.PosTerminalId,
                        principalSchema: "sales",
                        principalTable: "PosTerminal",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PosSale",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClientSaleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ReceiptNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PosTerminalId = table.Column<int>(type: "int", nullable: false),
                    PosSessionId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    AccountingPartyId = table.Column<int>(type: "int", nullable: true),
                    SoldAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    StockDate = table.Column<DateTime>(type: "date", nullable: true),
                    Net = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Vat = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Change = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    NeedsReview = table.Column<bool>(type: "bit", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PosSale", x => x.Id);
                    table.CheckConstraint("CK_PosSale_Change", "[Change] >= 0");
                    table.CheckConstraint("CK_PosSale_Total", "[Total] > 0 AND [Net] + [Vat] = [Total]");
                    table.ForeignKey(
                        name: "FK_PosSale_Customer_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "sales",
                        principalTable: "Customer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PosSale_PosSession_PosSessionId",
                        column: x => x.PosSessionId,
                        principalSchema: "sales",
                        principalTable: "PosSession",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PosSale_PosTerminal_PosTerminalId",
                        column: x => x.PosTerminalId,
                        principalSchema: "sales",
                        principalTable: "PosTerminal",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PosSessionCount",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PosSessionId = table.Column<int>(type: "int", nullable: false),
                    Method = table.Column<int>(type: "int", nullable: false),
                    Expected = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Counted = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Difference = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PosSessionCount", x => x.Id);
                    table.CheckConstraint("CK_PosSessionCount_Counted", "[Counted] >= 0");
                    table.ForeignKey(
                        name: "FK_PosSessionCount_PosSession_PosSessionId",
                        column: x => x.PosSessionId,
                        principalSchema: "sales",
                        principalTable: "PosSession",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PosSaleLine",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PosSaleId = table.Column<int>(type: "int", nullable: false),
                    Cost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Stocked = table.Column<bool>(type: "bit", nullable: false),
                    PriceNote = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ProductCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    UnitCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PriceIncludesVat = table.Column<bool>(type: "bit", nullable: false),
                    Discount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    VatCodeId = table.Column<int>(type: "int", nullable: false),
                    VatRatePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    CustomerPriceId = table.Column<int>(type: "int", nullable: true),
                    Net = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Vat = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PosSaleLine", x => x.Id);
                    table.CheckConstraint("CK_PosSaleLine_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_PosSaleLine_PosSale_PosSaleId",
                        column: x => x.PosSaleId,
                        principalSchema: "sales",
                        principalTable: "PosSale",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PosSalePayment",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PosSaleId = table.Column<int>(type: "int", nullable: false),
                    Method = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PosSalePayment", x => x.Id);
                    table.CheckConstraint("CK_PosSalePayment_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_PosSalePayment_PosSale_PosSaleId",
                        column: x => x.PosSaleId,
                        principalSchema: "sales",
                        principalTable: "PosSale",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PosSale_ClientSaleId",
                schema: "sales",
                table: "PosSale",
                column: "ClientSaleId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PosSale_CustomerId",
                schema: "sales",
                table: "PosSale",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_PosSale_NeedsReview",
                schema: "sales",
                table: "PosSale",
                column: "NeedsReview",
                filter: "[NeedsReview] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_PosSale_Number",
                schema: "sales",
                table: "PosSale",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PosSale_PosSessionId",
                schema: "sales",
                table: "PosSale",
                column: "PosSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_PosSale_PosTerminalId_ReceiptNumber",
                schema: "sales",
                table: "PosSale",
                columns: new[] { "PosTerminalId", "ReceiptNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PosSaleLine_PosSaleId",
                schema: "sales",
                table: "PosSaleLine",
                column: "PosSaleId");

            migrationBuilder.CreateIndex(
                name: "IX_PosSaleLine_ProductId",
                schema: "sales",
                table: "PosSaleLine",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PosSalePayment_PosSaleId",
                schema: "sales",
                table: "PosSalePayment",
                column: "PosSaleId");

            migrationBuilder.CreateIndex(
                name: "IX_PosSession_Number",
                schema: "sales",
                table: "PosSession",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PosSession_OpenPerTerminal",
                schema: "sales",
                table: "PosSession",
                column: "PosTerminalId",
                unique: true,
                filter: "[Status] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PosSession_PosTerminalId_OpenedAt",
                schema: "sales",
                table: "PosSession",
                columns: new[] { "PosTerminalId", "OpenedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PosSessionCount_PosSessionId_Method",
                schema: "sales",
                table: "PosSessionCount",
                columns: new[] { "PosSessionId", "Method" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PosTerminal_Code",
                schema: "sales",
                table: "PosTerminal",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PosTerminal_DeviceId",
                schema: "sales",
                table: "PosTerminal",
                column: "DeviceId",
                unique: true,
                filter: "[DeviceId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PosTerminal_ReceiptPrefix",
                schema: "sales",
                table: "PosTerminal",
                column: "ReceiptPrefix",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PosTerminal_WarehouseId",
                schema: "sales",
                table: "PosTerminal",
                column: "WarehouseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PosSaleLine",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "PosSalePayment",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "PosSessionCount",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "PosSale",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "PosSession",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "PosTerminal",
                schema: "sales");

            migrationBuilder.DropColumn(
                name: "PosPriceTolerance",
                schema: "sales",
                table: "Settings");
        }
    }
}
