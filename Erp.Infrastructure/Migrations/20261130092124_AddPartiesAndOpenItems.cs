using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPartiesAndOpenItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DueDate",
                schema: "acc",
                table: "VoucherLine",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PartyId",
                schema: "acc",
                table: "VoucherLine",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Party",
                schema: "acc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: true),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    ContactPerson = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Address = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Tin = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Bin = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CreditLimit = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    PaymentTermsDays = table.Column<int>(type: "int", nullable: false),
                    ControlAccountId = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_Party", x => x.Id);
                    table.CheckConstraint("CK_Party_Terms", "[PaymentTermsDays] >= 0 AND [CreditLimit] >= 0");
                    table.ForeignKey(
                        name: "FK_Party_Account_ControlAccountId",
                        column: x => x.ControlAccountId,
                        principalSchema: "acc",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OpenItem",
                schema: "acc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: true),
                    PartyId = table.Column<int>(type: "int", nullable: false),
                    VoucherId = table.Column<int>(type: "int", nullable: false),
                    VoucherNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    VoucherType = table.Column<int>(type: "int", nullable: false),
                    DocumentDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DueDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsCharge = table.Column<bool>(type: "bit", nullable: false),
                    OriginalAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    AllocatedAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    ControlAccountId = table.Column<int>(type: "int", nullable: false),
                    Narration = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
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
                    table.PrimaryKey("PK_OpenItem", x => x.Id);
                    table.CheckConstraint("CK_OpenItem_Amounts", "[OriginalAmount] > 0 AND [AllocatedAmount] >= 0 AND [AllocatedAmount] <= [OriginalAmount]");
                    table.ForeignKey(
                        name: "FK_OpenItem_Party_PartyId",
                        column: x => x.PartyId,
                        principalSchema: "acc",
                        principalTable: "Party",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Allocation",
                schema: "acc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<int>(type: "int", nullable: true),
                    VoucherId = table.Column<int>(type: "int", nullable: true),
                    ChargeItemId = table.Column<int>(type: "int", nullable: false),
                    CreditItemId = table.Column<int>(type: "int", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    IsApplied = table.Column<bool>(type: "bit", nullable: false),
                    AppliedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Allocation", x => x.Id);
                    table.CheckConstraint("CK_Allocation_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_Allocation_OpenItem_ChargeItemId",
                        column: x => x.ChargeItemId,
                        principalSchema: "acc",
                        principalTable: "OpenItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Allocation_OpenItem_CreditItemId",
                        column: x => x.CreditItemId,
                        principalSchema: "acc",
                        principalTable: "OpenItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VoucherLine_PartyId",
                schema: "acc",
                table: "VoucherLine",
                column: "PartyId");

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_ChargeItemId",
                schema: "acc",
                table: "Allocation",
                column: "ChargeItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_CreditItemId",
                schema: "acc",
                table: "Allocation",
                column: "CreditItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Allocation_VoucherId",
                schema: "acc",
                table: "Allocation",
                column: "VoucherId");

            migrationBuilder.CreateIndex(
                name: "IX_OpenItem_PartyId_IsCharge",
                schema: "acc",
                table: "OpenItem",
                columns: new[] { "PartyId", "IsCharge" });

            migrationBuilder.CreateIndex(
                name: "IX_OpenItem_VoucherId",
                schema: "acc",
                table: "OpenItem",
                column: "VoucherId");

            migrationBuilder.CreateIndex(
                name: "IX_Party_CompanyId_Kind_Code",
                schema: "acc",
                table: "Party",
                columns: new[] { "CompanyId", "Kind", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Party_ControlAccountId",
                schema: "acc",
                table: "Party",
                column: "ControlAccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Allocation",
                schema: "acc");

            migrationBuilder.DropTable(
                name: "OpenItem",
                schema: "acc");

            migrationBuilder.DropTable(
                name: "Party",
                schema: "acc");

            migrationBuilder.DropIndex(
                name: "IX_VoucherLine_PartyId",
                schema: "acc",
                table: "VoucherLine");

            migrationBuilder.DropColumn(
                name: "DueDate",
                schema: "acc",
                table: "VoucherLine");

            migrationBuilder.DropColumn(
                name: "PartyId",
                schema: "acc",
                table: "VoucherLine");
        }
    }
}
