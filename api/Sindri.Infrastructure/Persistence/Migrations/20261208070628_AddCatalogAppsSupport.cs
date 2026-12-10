using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddCatalogAppsSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DockerImage",
                table: "WebApps",
                type: "TEXT",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExtraPortsJson",
                table: "WebApps",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceType",
                table: "WebApps",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Git");

            migrationBuilder.AddColumn<string>(
                name: "TemplateId",
                table: "WebApps",
                type: "TEXT",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DockerImage",
                table: "WebApps");

            migrationBuilder.DropColumn(
                name: "ExtraPortsJson",
                table: "WebApps");

            migrationBuilder.DropColumn(
                name: "SourceType",
                table: "WebApps");

            migrationBuilder.DropColumn(
                name: "TemplateId",
                table: "WebApps");
        }
    }
}
