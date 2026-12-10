using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Servers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Host = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    Port = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 22),
                    Username = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    EncryptedPrivateKey = table.Column<string>(type: "TEXT", nullable: false),
                    EncryptedPassphrase = table.Column<string>(type: "TEXT", nullable: true),
                    DockerInstalled = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    CaddyEnabled = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    OsInfo = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Servers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DeployedServices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ServerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ServiceType = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    InstanceName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    InstallPath = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    EncryptedConnectionInfo = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeployedServices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeployedServices_Servers_ServerId",
                        column: x => x.ServerId,
                        principalTable: "Servers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WebApps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ServerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    RepoUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    Branch = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false, defaultValue: "main"),
                    EncryptedGitToken = table.Column<string>(type: "TEXT", nullable: true),
                    DockerfilePath = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false, defaultValue: "Dockerfile"),
                    InternalPort = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 8080),
                    Domain = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    HostPort = table.Column<int>(type: "INTEGER", nullable: true),
                    EncryptedEnvVars = table.Column<string>(type: "TEXT", nullable: true),
                    LastDeployStatus = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false, defaultValue: "Pending"),
                    LastDeployedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WebApps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WebApps_Servers_ServerId",
                        column: x => x.ServerId,
                        principalTable: "Servers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeployedServices_ServerId_InstanceName",
                table: "DeployedServices",
                columns: new[] { "ServerId", "InstanceName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WebApps_ServerId_Name",
                table: "WebApps",
                columns: new[] { "ServerId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeployedServices");

            migrationBuilder.DropTable(
                name: "WebApps");

            migrationBuilder.DropTable(
                name: "Servers");
        }
    }
}
