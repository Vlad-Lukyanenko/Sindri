using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddServerArchitecture : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Architecture",
                table: "Servers",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Architecture",
                table: "Servers");
        }
    }
}
