using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddYearEndAndIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Tamper protection for the audit trail: rows can be added, never changed or removed, whoever connects to the database.
            migrationBuilder.Sql(@"CREATE TRIGGER [acc].[TR_AuditLog_AppendOnly] ON [acc].[AuditLog]
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 51000, 'The accounting audit log is append-only: rows cannot be updated or deleted.', 1;
END");

            migrationBuilder.AddColumn<string>(
                name: "SourceKey",
                schema: "acc",
                table: "Voucher",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceModule",
                schema: "acc",
                table: "Voucher",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsClosing",
                schema: "acc",
                table: "LedgerEntry",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedAt",
                schema: "acc",
                table: "FiscalYear",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedBy",
                schema: "acc",
                table: "FiscalYear",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ClosingVoucherId",
                schema: "acc",
                table: "FiscalYear",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Voucher_CompanyId_SourceModule_SourceKey",
                schema: "acc",
                table: "Voucher",
                columns: new[] { "CompanyId", "SourceModule", "SourceKey" },
                unique: true,
                filter: "[SourceModule] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntry_IsClosing",
                schema: "acc",
                table: "LedgerEntry",
                column: "IsClosing");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER [acc].[TR_AuditLog_AppendOnly]");

            migrationBuilder.DropIndex(
                name: "IX_Voucher_CompanyId_SourceModule_SourceKey",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropIndex(
                name: "IX_LedgerEntry_IsClosing",
                schema: "acc",
                table: "LedgerEntry");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropColumn(
                name: "SourceModule",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropColumn(
                name: "IsClosing",
                schema: "acc",
                table: "LedgerEntry");

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                schema: "acc",
                table: "FiscalYear");

            migrationBuilder.DropColumn(
                name: "ClosedBy",
                schema: "acc",
                table: "FiscalYear");

            migrationBuilder.DropColumn(
                name: "ClosingVoucherId",
                schema: "acc",
                table: "FiscalYear");
        }
    }
}
