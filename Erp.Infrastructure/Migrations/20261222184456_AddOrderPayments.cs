using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "UpfrontBillDate",
                schema: "pi",
                table: "PurchaseOrder",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UpfrontBillNo",
                schema: "pi",
                table: "PurchaseOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UpfrontBilledBy",
                schema: "pi",
                table: "PurchaseOrder",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UpfrontVatCodeId",
                schema: "pi",
                table: "PurchaseOrder",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrepaidGoodsAccount",
                schema: "pi",
                table: "PostingSettings",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SupplierPayment",
                schema: "pi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    PaymentDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CashAccountCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CancelReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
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
                    table.PrimaryKey("PK_SupplierPayment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierPayment_PurchaseOrder_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "pi",
                        principalTable: "PurchaseOrder",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierPayment_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalSchema: "pi",
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayment_Number",
                schema: "pi",
                table: "SupplierPayment",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayment_OrderId",
                schema: "pi",
                table: "SupplierPayment",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayment_SupplierId",
                schema: "pi",
                table: "SupplierPayment",
                column: "SupplierId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupplierPayment",
                schema: "pi");

            migrationBuilder.DropColumn(
                name: "UpfrontBillDate",
                schema: "pi",
                table: "PurchaseOrder");

            migrationBuilder.DropColumn(
                name: "UpfrontBillNo",
                schema: "pi",
                table: "PurchaseOrder");

            migrationBuilder.DropColumn(
                name: "UpfrontBilledBy",
                schema: "pi",
                table: "PurchaseOrder");

            migrationBuilder.DropColumn(
                name: "UpfrontVatCodeId",
                schema: "pi",
                table: "PurchaseOrder");

            migrationBuilder.DropColumn(
                name: "PrepaidGoodsAccount",
                schema: "pi",
                table: "PostingSettings");
        }
    }
}
