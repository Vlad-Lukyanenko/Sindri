using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddBackupRestoreSystem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GoogleClientSecret",
                table: "SystemSettings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AppBackupPolicies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AppId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    CronExpression = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false, defaultValue: "0 2 * * *"),
                    DestinationIdsJson = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "[]"),
                    RetentionCount = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 7),
                    IncludeDatabaseDump = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true),
                    IncludeVolumes = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppBackupPolicies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppBackupPolicies_WebApps_AppId",
                        column: x => x.AppId,
                        principalTable: "WebApps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BackupDestinations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    ProviderType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    EncryptedCredentialsJson = table.Column<string>(type: "TEXT", nullable: false),
                    BasePath = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastTestedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastTestStatus = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false, defaultValue: "NotTested")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BackupDestinations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BackupDestinations_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BackupSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AppId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DestinationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TriggerType = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    ArtifactPath = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    SizeBytes = table.Column<long>(type: "INTEGER", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ErrorMessage = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BackupSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BackupSnapshots_BackupDestinations_DestinationId",
                        column: x => x.DestinationId,
                        principalTable: "BackupDestinations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BackupSnapshots_WebApps_AppId",
                        column: x => x.AppId,
                        principalTable: "WebApps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppBackupPolicies_AppId",
                table: "AppBackupPolicies",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BackupDestinations_OwnerUserId",
                table: "BackupDestinations",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BackupDestinations_OwnerUserId_Name",
                table: "BackupDestinations",
                columns: new[] { "OwnerUserId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BackupSnapshots_AppId_StartedAt",
                table: "BackupSnapshots",
                columns: new[] { "AppId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BackupSnapshots_DestinationId_StartedAt",
                table: "BackupSnapshots",
                columns: new[] { "DestinationId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BackupSnapshots_Status_StartedAt",
                table: "BackupSnapshots",
                columns: new[] { "Status", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppBackupPolicies");

            migrationBuilder.DropTable(
                name: "BackupSnapshots");

            migrationBuilder.DropTable(
                name: "BackupDestinations");

            migrationBuilder.DropColumn(
                name: "GoogleClientSecret",
                table: "SystemSettings");
        }
    }
}
