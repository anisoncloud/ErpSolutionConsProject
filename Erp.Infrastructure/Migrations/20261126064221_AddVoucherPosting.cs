using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVoucherPosting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAt",
                schema: "acc",
                table: "Voucher",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedBy",
                schema: "acc",
                table: "Voucher",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PostedAt",
                schema: "acc",
                table: "Voucher",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PostedBy",
                schema: "acc",
                table: "Voucher",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                schema: "acc",
                table: "Voucher",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                schema: "acc",
                table: "Voucher",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubmittedBy",
                schema: "acc",
                table: "Voucher",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApprovalRecord",
                schema: "acc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VoucherId = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ActedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ActedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalRecord", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LedgerEntry",
                schema: "acc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: true),
                    VoucherId = table.Column<int>(type: "int", nullable: false),
                    VoucherLineId = table.Column<int>(type: "int", nullable: false),
                    VoucherNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AccountId = table.Column<int>(type: "int", nullable: false),
                    FiscalPeriodId = table.Column<int>(type: "int", nullable: false),
                    PostingDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Debit = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Credit = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Narration = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LedgerEntry", x => x.Id);
                    table.CheckConstraint("CK_LedgerEntry_OneSided", "([Debit] > 0 AND [Credit] = 0) OR ([Credit] > 0 AND [Debit] = 0)");
                    table.ForeignKey(
                        name: "FK_LedgerEntry_Account_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "acc",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VoucherSequence",
                schema: "acc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: true),
                    VoucherType = table.Column<int>(type: "int", nullable: false),
                    FiscalYearId = table.Column<int>(type: "int", nullable: false),
                    LastNumber = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_VoucherSequence", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalRecord_VoucherId",
                schema: "acc",
                table: "ApprovalRecord",
                column: "VoucherId");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntry_AccountId_PostingDate",
                schema: "acc",
                table: "LedgerEntry",
                columns: new[] { "AccountId", "PostingDate" });

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntry_FiscalPeriodId",
                schema: "acc",
                table: "LedgerEntry",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntry_VoucherId",
                schema: "acc",
                table: "LedgerEntry",
                column: "VoucherId");

            migrationBuilder.CreateIndex(
                name: "IX_VoucherSequence_CompanyId_VoucherType_FiscalYearId",
                schema: "acc",
                table: "VoucherSequence",
                columns: new[] { "CompanyId", "VoucherType", "FiscalYearId" },
                unique: true,
                filter: "[CompanyId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApprovalRecord",
                schema: "acc");

            migrationBuilder.DropTable(
                name: "LedgerEntry",
                schema: "acc");

            migrationBuilder.DropTable(
                name: "VoucherSequence",
                schema: "acc");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropColumn(
                name: "ApprovedBy",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropColumn(
                name: "PostedAt",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropColumn(
                name: "PostedBy",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                schema: "acc",
                table: "Voucher");

            migrationBuilder.DropColumn(
                name: "SubmittedBy",
                schema: "acc",
                table: "Voucher");
        }
    }
}
