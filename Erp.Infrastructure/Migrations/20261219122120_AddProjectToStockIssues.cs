using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectToStockIssues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                schema: "pi",
                table: "StockIssue",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkArea",
                schema: "pi",
                table: "StockIssue",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockIssue_ProjectId",
                schema: "pi",
                table: "StockIssue",
                column: "ProjectId");

            // Issues already taken from a project's site store belong to that project.
            migrationBuilder.Sql(@"UPDATE i SET i.ProjectId = p.Id
FROM [pi].[StockIssue] i
JOIN [con].[Project] p ON p.WarehouseId = i.WarehouseId AND p.IsDeleted = 0
WHERE i.ProjectId IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockIssue_ProjectId",
                schema: "pi",
                table: "StockIssue");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                schema: "pi",
                table: "StockIssue");

            migrationBuilder.DropColumn(
                name: "WorkArea",
                schema: "pi",
                table: "StockIssue");
        }
    }
}
