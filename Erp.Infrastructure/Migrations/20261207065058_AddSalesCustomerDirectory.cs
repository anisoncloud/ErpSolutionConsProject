using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesCustomerDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SalesCustomerId",
                schema: "acc",
                table: "Party",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Customer",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    PhoneKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Tin = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Bin = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CreditLimit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PaymentTermsDays = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsWalkIn = table.Column<bool>(type: "bit", nullable: false),
                    CrmCompanyId = table.Column<int>(type: "int", nullable: true),
                    AccountingPartyId = table.Column<int>(type: "int", nullable: true),
                    BecameCustomerAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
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
                    table.PrimaryKey("PK_Customer", x => x.Id);
                    table.CheckConstraint("CK_Customer_CreditLimit", "[CreditLimit] >= 0");
                    table.CheckConstraint("CK_Customer_Terms", "[PaymentTermsDays] >= 0 AND [PaymentTermsDays] <= 365");
                });

            migrationBuilder.CreateTable(
                name: "CustomerContact",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_CustomerContact", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerContact_Customer_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "sales",
                        principalTable: "Customer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Party_CompanyId_Kind_SalesCustomerId",
                schema: "acc",
                table: "Party",
                columns: new[] { "CompanyId", "Kind", "SalesCustomerId" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [SalesCustomerId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Customer_AccountingPartyId",
                schema: "sales",
                table: "Customer",
                column: "AccountingPartyId",
                unique: true,
                filter: "[AccountingPartyId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Customer_ClientId",
                schema: "sales",
                table: "Customer",
                column: "ClientId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customer_Code",
                schema: "sales",
                table: "Customer",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Customer_CrmCompanyId",
                schema: "sales",
                table: "Customer",
                column: "CrmCompanyId",
                unique: true,
                filter: "[CrmCompanyId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Customer_IsWalkIn",
                schema: "sales",
                table: "Customer",
                column: "IsWalkIn",
                unique: true,
                filter: "[IsWalkIn] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Customer_Name",
                schema: "sales",
                table: "Customer",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_Customer_PhoneKey",
                schema: "sales",
                table: "Customer",
                column: "PhoneKey");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerContact_CustomerId",
                schema: "sales",
                table: "CustomerContact",
                column: "CustomerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerContact",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "Customer",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "IX_Party_CompanyId_Kind_SalesCustomerId",
                schema: "acc",
                table: "Party");

            migrationBuilder.DropColumn(
                name: "SalesCustomerId",
                schema: "acc",
                table: "Party");
        }
    }
}
