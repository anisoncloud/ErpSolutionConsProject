using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDirectPurchase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DirectPurchase",
                schema: "pi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PurchaseDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    WarehouseId = table.Column<int>(type: "int", nullable: false),
                    ProjectId = table.Column<int>(type: "int", nullable: true),
                    SupplierId = table.Column<int>(type: "int", nullable: true),
                    VendorName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    BillNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Payment = table.Column<int>(type: "int", nullable: false),
                    CashAccountCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    PostedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    PostedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ReversalReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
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
                    table.PrimaryKey("PK_DirectPurchase", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DirectPurchase_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalSchema: "pi",
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DirectPurchase_Warehouse_WarehouseId",
                        column: x => x.WarehouseId,
                        principalSchema: "pi",
                        principalTable: "Warehouse",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DirectPurchaseLine",
                schema: "pi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PurchaseId = table.Column<int>(type: "int", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TruckCount = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    VehicleNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    ChallanNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DirectPurchaseLine", x => x.Id);
                    table.CheckConstraint("CK_DirectPurchaseLine_Quantity", "[Quantity] > 0 AND [UnitPrice] >= 0");
                    table.ForeignKey(
                        name: "FK_DirectPurchaseLine_DirectPurchase_PurchaseId",
                        column: x => x.PurchaseId,
                        principalSchema: "pi",
                        principalTable: "DirectPurchase",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DirectPurchaseLine_Product_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "pi",
                        principalTable: "Product",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DirectPurchase_Number",
                schema: "pi",
                table: "DirectPurchase",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DirectPurchase_ProjectId",
                schema: "pi",
                table: "DirectPurchase",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectPurchase_PurchaseDate",
                schema: "pi",
                table: "DirectPurchase",
                column: "PurchaseDate");

            migrationBuilder.CreateIndex(
                name: "IX_DirectPurchase_Status",
                schema: "pi",
                table: "DirectPurchase",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_DirectPurchase_SupplierId",
                schema: "pi",
                table: "DirectPurchase",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectPurchase_WarehouseId",
                schema: "pi",
                table: "DirectPurchase",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectPurchaseLine_ProductId",
                schema: "pi",
                table: "DirectPurchaseLine",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_DirectPurchaseLine_PurchaseId",
                schema: "pi",
                table: "DirectPurchaseLine",
                column: "PurchaseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DirectPurchaseLine",
                schema: "pi");

            migrationBuilder.DropTable(
                name: "DirectPurchase",
                schema: "pi");
        }
    }
}
