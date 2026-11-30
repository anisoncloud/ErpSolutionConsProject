using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTaxCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsTaxLine",
                schema: "acc",
                table: "VoucherLine",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "TaxBase",
                schema: "acc",
                table: "VoucherLine",
                type: "decimal(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TaxCodeId",
                schema: "acc",
                table: "VoucherLine",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TaxRate",
                schema: "acc",
                table: "VoucherLine",
                type: "decimal(9,4)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TaxCode",
                schema: "acc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    RatePercent = table.Column<decimal>(type: "decimal(9,4)", nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EffectiveTo = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LedgerAccountId = table.Column<int>(type: "int", nullable: true),
                    Rounding = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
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
                    table.PrimaryKey("PK_TaxCode", x => x.Id);
                    table.CheckConstraint("CK_TaxCode_Rate", "[RatePercent] >= 0 AND [RatePercent] <= 100");
                    table.ForeignKey(
                        name: "FK_TaxCode_Account_LedgerAccountId",
                        column: x => x.LedgerAccountId,
                        principalSchema: "acc",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VoucherLine_IsTaxLine_TaxCodeId",
                schema: "acc",
                table: "VoucherLine",
                columns: new[] { "IsTaxLine", "TaxCodeId" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxCode_CompanyId_Code",
                schema: "acc",
                table: "TaxCode",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TaxCode_LedgerAccountId",
                schema: "acc",
                table: "TaxCode",
                column: "LedgerAccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaxCode",
                schema: "acc");

            migrationBuilder.DropIndex(
                name: "IX_VoucherLine_IsTaxLine_TaxCodeId",
                schema: "acc",
                table: "VoucherLine");

            migrationBuilder.DropColumn(
                name: "IsTaxLine",
                schema: "acc",
                table: "VoucherLine");

            migrationBuilder.DropColumn(
                name: "TaxBase",
                schema: "acc",
                table: "VoucherLine");

            migrationBuilder.DropColumn(
                name: "TaxCodeId",
                schema: "acc",
                table: "VoucherLine");

            migrationBuilder.DropColumn(
                name: "TaxRate",
                schema: "acc",
                table: "VoucherLine");
        }
    }
}
