using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddCustomComposeDeployments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ComposeContent",
                table: "WebApps",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ComposeFilePath",
                table: "WebApps",
                type: "TEXT",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeploymentMode",
                table: "WebApps",
                type: "TEXT",
                nullable: false,
                defaultValue: "Dockerfile");

            migrationBuilder.AddColumn<string>(
                name: "TargetServiceName",
                table: "WebApps",
                type: "TEXT",
                maxLength: 128,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ComposeContent",
                table: "WebApps");

            migrationBuilder.DropColumn(
                name: "ComposeFilePath",
                table: "WebApps");

            migrationBuilder.DropColumn(
                name: "DeploymentMode",
                table: "WebApps");

            migrationBuilder.DropColumn(
                name: "TargetServiceName",
                table: "WebApps");
        }
    }
}
