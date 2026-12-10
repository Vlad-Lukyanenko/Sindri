using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevOpsTools.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddServerOsCompatibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OsCompatibility",
                table: "Servers",
                type: "TEXT",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OsCompatibility",
                table: "Servers");
        }
    }
}
