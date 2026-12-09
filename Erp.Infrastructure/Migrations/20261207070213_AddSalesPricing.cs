using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsService",
                schema: "pi",
                table: "Product",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "PriceIncludesVat",
                schema: "pi",
                table: "Product",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SalesVatCodeId",
                schema: "pi",
                table: "Product",
                type: "int",
                nullable: true);

            // Until now the product screen called every product that is not stocked a "Service (not stocked)": keep that meaning.
            migrationBuilder.Sql("UPDATE [pi].[Product] SET [IsService] = 1 WHERE [IsStocked] = 0;");

            migrationBuilder.CreateTable(
                name: "CustomerPrice",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PriceIncludesVat = table.Column<bool>(type: "bit", nullable: false),
                    VatCodeId = table.Column<int>(type: "int", nullable: true),
                    ValidFrom = table.Column<DateTime>(type: "date", nullable: false),
                    ValidTo = table.Column<DateTime>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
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
                    table.PrimaryKey("PK_CustomerPrice", x => x.Id);
                    table.CheckConstraint("CK_CustomerPrice_Dates", "[ValidTo] IS NULL OR [ValidTo] >= [ValidFrom]");
                    table.CheckConstraint("CK_CustomerPrice_Price", "[Price] >= 0");
                    table.ForeignKey(
                        name: "FK_CustomerPrice_Customer_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "sales",
                        principalTable: "Customer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPrice_CustomerId_ProductId_ValidFrom",
                schema: "sales",
                table: "CustomerPrice",
                columns: new[] { "CustomerId", "ProductId", "ValidFrom" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPrice_ProductId",
                schema: "sales",
                table: "CustomerPrice",
                column: "ProductId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerPrice",
                schema: "sales");

            migrationBuilder.DropColumn(
                name: "IsService",
                schema: "pi",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "PriceIncludesVat",
                schema: "pi",
                table: "Product");

            migrationBuilder.DropColumn(
                name: "SalesVatCodeId",
                schema: "pi",
                table: "Product");
        }
    }
}
