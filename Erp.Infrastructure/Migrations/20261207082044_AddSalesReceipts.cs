using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "TaxAsCharged",
                schema: "acc",
                table: "Voucher",
                newName: "LockedToSource");

            migrationBuilder.AddColumn<decimal>(
                name: "PaidAmount",
                schema: "sales",
                table: "SalesInvoice",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "SourceKey",
                schema: "acc",
                table: "Allocation",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceModule",
                schema: "acc",
                table: "Allocation",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CustomerReceipt",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Number = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    ReceiptDate = table.Column<DateTime>(type: "date", nullable: false),
                    Method = table.Column<int>(type: "int", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    CashAccountCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CashAccountName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    PostedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    PostedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AccountingPartyId = table.Column<int>(type: "int", nullable: true),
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
                    table.PrimaryKey("PK_CustomerReceipt", x => x.Id);
                    table.CheckConstraint("CK_CustomerReceipt_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_CustomerReceipt_Customer_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "sales",
                        principalTable: "Customer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReceiptAllocation",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerReceiptId = table.Column<int>(type: "int", nullable: false),
                    SalesInvoiceId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    IsApplied = table.Column<bool>(type: "bit", nullable: false),
                    AppliedOn = table.Column<DateTime>(type: "date", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptAllocation", x => x.Id);
                    table.CheckConstraint("CK_ReceiptAllocation_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_ReceiptAllocation_CustomerReceipt_CustomerReceiptId",
                        column: x => x.CustomerReceiptId,
                        principalSchema: "sales",
                        principalTable: "CustomerReceipt",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ReceiptAllocation_SalesInvoice_SalesInvoiceId",
                        column: x => x.SalesInvoiceId,
                        principalSchema: "sales",
                        principalTable: "SalesInvoice",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalesInvoice_Paid",
                schema: "sales",
                table: "SalesInvoice",
                sql: "[PaidAmount] >= 0 AND [PaidAmount] <= [Total]");

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_CompanyId_SourceModule_SourceKey",
                schema: "acc",
                table: "Allocation",
                columns: new[] { "CompanyId", "SourceModule", "SourceKey" },
                unique: true,
                filter: "[SourceModule] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReceipt_CustomerId",
                schema: "sales",
                table: "CustomerReceipt",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReceipt_Number",
                schema: "sales",
                table: "CustomerReceipt",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptAllocation_CustomerReceiptId",
                schema: "sales",
                table: "ReceiptAllocation",
                column: "CustomerReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptAllocation_SalesInvoiceId",
                schema: "sales",
                table: "ReceiptAllocation",
                column: "SalesInvoiceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReceiptAllocation",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "CustomerReceipt",
                schema: "sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SalesInvoice_Paid",
                schema: "sales",
                table: "SalesInvoice");

            migrationBuilder.DropIndex(
                name: "IX_Allocation_CompanyId_SourceModule_SourceKey",
                schema: "acc",
                table: "Allocation");

            migrationBuilder.DropColumn(
                name: "PaidAmount",
                schema: "sales",
                table: "SalesInvoice");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                schema: "acc",
                table: "Allocation");

            migrationBuilder.DropColumn(
                name: "SourceModule",
                schema: "acc",
                table: "Allocation");

            migrationBuilder.RenameColumn(
                name: "LockedToSource",
                schema: "acc",
                table: "Voucher",
                newName: "TaxAsCharged");
        }
    }
}
