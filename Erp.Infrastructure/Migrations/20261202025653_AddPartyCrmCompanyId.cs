using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPartyCrmCompanyId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CrmCompanyId",
                schema: "acc",
                table: "Party",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Party_CompanyId_Kind_CrmCompanyId",
                schema: "acc",
                table: "Party",
                columns: new[] { "CompanyId", "Kind", "CrmCompanyId" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [CrmCompanyId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Party_CompanyId_Kind_CrmCompanyId",
                schema: "acc",
                table: "Party");

            migrationBuilder.DropColumn(
                name: "CrmCompanyId",
                schema: "acc",
                table: "Party");
        }
    }
}
