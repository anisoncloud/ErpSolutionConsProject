using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PurchaseSupplierId",
                schema: "acc",
                table: "Party",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Supplier",
                schema: "pi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Website = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    Tin = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Bin = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    PaymentTermsDays = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    AccountingPartyId = table.Column<int>(type: "int", nullable: true),
                    BecameSupplierAt = table.Column<DateTime>(type: "datetime2", nullable: true),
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
                    table.PrimaryKey("PK_Supplier", x => x.Id);
                    table.CheckConstraint("CK_Supplier_Terms", "[PaymentTermsDays] >= 0 AND [PaymentTermsDays] <= 365");
                });

            migrationBuilder.CreateTable(
                name: "SupplierContact",
                schema: "pi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Designation = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsPrimary = table.Column<bool>(type: "bit", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierContact", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierContact_Supplier_SupplierId",
                        column: x => x.SupplierId,
                        principalSchema: "pi",
                        principalTable: "Supplier",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierQuotation_SupplierId",
                schema: "pi",
                table: "SupplierQuotation",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_Party_CompanyId_Kind_PurchaseSupplierId",
                schema: "acc",
                table: "Party",
                columns: new[] { "CompanyId", "Kind", "PurchaseSupplierId" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [PurchaseSupplierId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Supplier_AccountingPartyId",
                schema: "pi",
                table: "Supplier",
                column: "AccountingPartyId",
                unique: true,
                filter: "[AccountingPartyId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Supplier_Code",
                schema: "pi",
                table: "Supplier",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Supplier_Name",
                schema: "pi",
                table: "Supplier",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierContact_SupplierId",
                schema: "pi",
                table: "SupplierContact",
                column: "SupplierId");

            // Until now a supplier id in pi.* was an Accounting party id. Copy every supplier party into the directory with the same id,
            // already final (linked both ways), so existing RFQs, orders, invoices and product links keep pointing at the same supplier.
            // Ids that documents use but that are not supplier parties get an inactive placeholder, so the foreign keys can be added.
            migrationBuilder.Sql(@"
SET IDENTITY_INSERT [pi].[Supplier] ON;

WITH src AS (
    SELECT p.*, ROW_NUMBER() OVER (PARTITION BY p.[Code], p.[IsDeleted] ORDER BY p.[Id]) AS rn
    FROM [acc].[Party] p WHERE p.[Kind] = 2
)
INSERT INTO [pi].[Supplier] ([Id], [Code], [Name], [Address], [Phone], [Email], [Tin], [Bin], [PaymentTermsDays], [AccountingPartyId],
    [BecameSupplierAt], [CreatedBy], [CreatedAt], [UpdatedBy], [UpdatedAt], [IsDeleted], [IsActive])
SELECT [Id],
    CASE WHEN rn = 1 OR [IsDeleted] = 1 THEN [Code] ELSE LEFT([Code], 8) + '-' + CAST([Id] AS nvarchar(11)) END,
    [Name], [Address], [Phone], [Email], [Tin], [Bin],
    CASE WHEN [PaymentTermsDays] > 365 THEN 365 ELSE [PaymentTermsDays] END,
    [Id], [CreatedAt], [CreatedBy], [CreatedAt], [UpdatedBy], [UpdatedAt], [IsDeleted], [IsActive]
FROM src;

WITH used AS (
    SELECT [SupplierId] AS Id FROM [pi].[PurchaseOrder]
    UNION SELECT [SupplierId] FROM [pi].[RfqSupplier]
    UNION SELECT [SupplierId] FROM [pi].[SupplierQuotation]
    UNION SELECT [SupplierId] FROM [pi].[SupplierInvoice]
    UNION SELECT [SupplierId] FROM [pi].[SupplierProduct]
)
INSERT INTO [pi].[Supplier] ([Id], [Code], [Name], [PaymentTermsDays], [CreatedBy], [CreatedAt], [UpdatedAt], [IsDeleted], [IsActive])
SELECT u.Id, 'MISSING-' + CAST(u.Id AS nvarchar(11)), 'Supplier #' + CAST(u.Id AS nvarchar(11)) + ' (not found in Accounting)', 0,
    'migration', SYSUTCDATETIME(), '0001-01-01', 0, 0
FROM used u WHERE NOT EXISTS (SELECT 1 FROM [pi].[Supplier] s WHERE s.[Id] = u.Id);

SET IDENTITY_INSERT [pi].[Supplier] OFF;

INSERT INTO [pi].[SupplierContact] ([SupplierId], [Name], [IsPrimary], [CreatedBy], [CreatedAt], [UpdatedAt], [IsDeleted], [IsActive])
SELECT p.[Id], LEFT(p.[ContactPerson], 100), 1, 'migration', SYSUTCDATETIME(), '0001-01-01', 0, 1
FROM [acc].[Party] p WHERE p.[Kind] = 2 AND p.[ContactPerson] IS NOT NULL AND LTRIM(RTRIM(p.[ContactPerson])) <> '';

UPDATE [acc].[Party] SET [PurchaseSupplierId] = [Id] WHERE [Kind] = 2;
");

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrder_Supplier_SupplierId",
                schema: "pi",
                table: "PurchaseOrder",
                column: "SupplierId",
                principalSchema: "pi",
                principalTable: "Supplier",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RfqSupplier_Supplier_SupplierId",
                schema: "pi",
                table: "RfqSupplier",
                column: "SupplierId",
                principalSchema: "pi",
                principalTable: "Supplier",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierInvoice_Supplier_SupplierId",
                schema: "pi",
                table: "SupplierInvoice",
                column: "SupplierId",
                principalSchema: "pi",
                principalTable: "Supplier",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierProduct_Supplier_SupplierId",
                schema: "pi",
                table: "SupplierProduct",
                column: "SupplierId",
                principalSchema: "pi",
                principalTable: "Supplier",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierQuotation_Supplier_SupplierId",
                schema: "pi",
                table: "SupplierQuotation",
                column: "SupplierId",
                principalSchema: "pi",
                principalTable: "Supplier",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseOrder_Supplier_SupplierId",
                schema: "pi",
                table: "PurchaseOrder");

            migrationBuilder.DropForeignKey(
                name: "FK_RfqSupplier_Supplier_SupplierId",
                schema: "pi",
                table: "RfqSupplier");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierInvoice_Supplier_SupplierId",
                schema: "pi",
                table: "SupplierInvoice");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierProduct_Supplier_SupplierId",
                schema: "pi",
                table: "SupplierProduct");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierQuotation_Supplier_SupplierId",
                schema: "pi",
                table: "SupplierQuotation");

            migrationBuilder.DropTable(
                name: "SupplierContact",
                schema: "pi");

            migrationBuilder.DropTable(
                name: "Supplier",
                schema: "pi");

            migrationBuilder.DropIndex(
                name: "IX_SupplierQuotation_SupplierId",
                schema: "pi",
                table: "SupplierQuotation");

            migrationBuilder.DropIndex(
                name: "IX_Party_CompanyId_Kind_PurchaseSupplierId",
                schema: "acc",
                table: "Party");

            migrationBuilder.DropColumn(
                name: "PurchaseSupplierId",
                schema: "acc",
                table: "Party");
        }
    }
}
