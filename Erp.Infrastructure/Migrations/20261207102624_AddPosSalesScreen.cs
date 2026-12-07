using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPosSalesScreen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PosCardAccount",
                schema: "sales",
                table: "Settings",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PosCashAccount",
                schema: "sales",
                table: "Settings",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "PosWalkInPartyId",
                schema: "sales",
                table: "Settings",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PosWalletAccount",
                schema: "sales",
                table: "Settings",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ReceiptFooter",
                schema: "sales",
                table: "Settings",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptHeader",
                schema: "sales",
                table: "Settings",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedQuantity",
                schema: "sales",
                table: "PosSaleLine",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "CreditReturned",
                schema: "sales",
                table: "PosSale",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                schema: "sales",
                table: "PosSale",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "sales",
                table: "PosSale",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.CreateTable(
                name: "PosReturn",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClientReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PosTerminalId = table.Column<int>(type: "int", nullable: false),
                    PosSessionId = table.Column<int>(type: "int", nullable: false),
                    PosSaleId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    AccountingPartyId = table.Column<int>(type: "int", nullable: true),
                    ReturnedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    StockDate = table.Column<DateTime>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    RefundMethod = table.Column<int>(type: "int", nullable: false),
                    Net = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Vat = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PosReturn", x => x.Id);
                    table.CheckConstraint("CK_PosReturn_Total", "[Total] >= 0 AND [Net] + [Vat] = [Total]");
                    table.ForeignKey(
                        name: "FK_PosReturn_Customer_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "sales",
                        principalTable: "Customer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PosReturn_PosSale_PosSaleId",
                        column: x => x.PosSaleId,
                        principalSchema: "sales",
                        principalTable: "PosSale",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PosReturn_PosSession_PosSessionId",
                        column: x => x.PosSessionId,
                        principalSchema: "sales",
                        principalTable: "PosSession",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PosReturn_PosTerminal_PosTerminalId",
                        column: x => x.PosTerminalId,
                        principalSchema: "sales",
                        principalTable: "PosTerminal",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PosReturnLine",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PosReturnId = table.Column<int>(type: "int", nullable: false),
                    PosSaleLineId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ProductCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    UnitCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    VatCodeId = table.Column<int>(type: "int", nullable: false),
                    VatRatePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    Net = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Vat = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Cost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Stocked = table.Column<bool>(type: "bit", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PosReturnLine", x => x.Id);
                    table.CheckConstraint("CK_PosReturnLine_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_PosReturnLine_PosReturn_PosReturnId",
                        column: x => x.PosReturnId,
                        principalSchema: "sales",
                        principalTable: "PosReturn",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PosReturnLine_PosSaleLine_PosSaleLineId",
                        column: x => x.PosSaleLineId,
                        principalSchema: "sales",
                        principalTable: "PosSaleLine",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PosReturn_ClientReturnId",
                schema: "sales",
                table: "PosReturn",
                column: "ClientReturnId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PosReturn_CustomerId",
                schema: "sales",
                table: "PosReturn",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_PosReturn_Number",
                schema: "sales",
                table: "PosReturn",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PosReturn_PosSaleId",
                schema: "sales",
                table: "PosReturn",
                column: "PosSaleId");

            migrationBuilder.CreateIndex(
                name: "IX_PosReturn_PosSessionId",
                schema: "sales",
                table: "PosReturn",
                column: "PosSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_PosReturn_PosTerminalId",
                schema: "sales",
                table: "PosReturn",
                column: "PosTerminalId");

            migrationBuilder.CreateIndex(
                name: "IX_PosReturnLine_PosReturnId",
                schema: "sales",
                table: "PosReturnLine",
                column: "PosReturnId");

            migrationBuilder.CreateIndex(
                name: "IX_PosReturnLine_PosSaleLineId",
                schema: "sales",
                table: "PosReturnLine",
                column: "PosSaleLineId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PosReturnLine",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "PosReturn",
                schema: "sales");

            migrationBuilder.DropColumn(
                name: "PosCardAccount",
                schema: "sales",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "PosCashAccount",
                schema: "sales",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "PosWalkInPartyId",
                schema: "sales",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "PosWalletAccount",
                schema: "sales",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ReceiptFooter",
                schema: "sales",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ReceiptHeader",
                schema: "sales",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ReturnedQuantity",
                schema: "sales",
                table: "PosSaleLine");

            migrationBuilder.DropColumn(
                name: "CreditReturned",
                schema: "sales",
                table: "PosSale");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                schema: "sales",
                table: "PosSale");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "sales",
                table: "PosSale");
        }
    }
}
