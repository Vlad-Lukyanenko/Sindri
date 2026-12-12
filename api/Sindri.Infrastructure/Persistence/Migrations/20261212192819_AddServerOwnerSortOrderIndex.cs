using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddServerOwnerSortOrderIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Servers_OwnerUserId",
                table: "Servers");

            migrationBuilder.CreateIndex(
                name: "IX_Servers_OwnerUserId_SortOrder",
                table: "Servers",
                columns: new[] { "OwnerUserId", "SortOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Servers_OwnerUserId_SortOrder",
                table: "Servers");

            migrationBuilder.CreateIndex(
                name: "IX_Servers_OwnerUserId",
                table: "Servers",
                column: "OwnerUserId");
        }
    }
}
