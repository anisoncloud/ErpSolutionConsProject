using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderProject : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                schema: "pi",
                table: "PurchaseOrder",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrder_ProjectId",
                schema: "pi",
                table: "PurchaseOrder",
                column: "ProjectId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrder_ProjectId",
                schema: "pi",
                table: "PurchaseOrder");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                schema: "pi",
                table: "PurchaseOrder");
        }
    }
}
