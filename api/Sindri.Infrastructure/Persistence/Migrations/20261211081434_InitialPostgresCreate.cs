using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class InitialPostgresCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SystemSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AllowRegistration = table.Column<bool>(type: "boolean", nullable: true),
                    GoogleAuthEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    GoogleClientId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    GoogleClientSecret = table.Column<string>(type: "text", nullable: true),
                    AdminEmails = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    PasswordHash = table.Column<string>(type: "text", nullable: true),
                    IsEmailConfirmed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    Role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "User"),
                    GoogleSub = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    AvatarUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Theme = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "midnight"),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AlertSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    TelegramBotToken = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TelegramChatId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    DeadManSwitchUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CheckIntervalSeconds = table.Column<int>(type: "integer", nullable: false, defaultValue: 60),
                    DiskThresholdPercent = table.Column<int>(type: "integer", nullable: false, defaultValue: 85),
                    CpuThresholdPercent = table.Column<int>(type: "integer", nullable: false, defaultValue: 90),
                    RamThresholdPercent = table.Column<int>(type: "integer", nullable: false, defaultValue: 90),
                    SustainedMinutes = table.Column<int>(type: "integer", nullable: false, defaultValue: 5)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertSettings_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserEmail = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TargetType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TargetId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    TargetName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Details = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IpAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuditLogs_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AuthTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthTokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuthTokens_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BackupDestinations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ProviderType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    EncryptedCredentialsJson = table.Column<string>(type: "text", nullable: false),
                    BasePath = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastTestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastTestStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "NotTested")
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
                name: "Servers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Port = table.Column<int>(type: "integer", nullable: false, defaultValue: 22),
                    MachineId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Username = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    EncryptedPrivateKey = table.Column<string>(type: "text", nullable: false),
                    EncryptedPassphrase = table.Column<string>(type: "text", nullable: true),
                    DockerInstalled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CaddyEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    IsMonitoringEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    AutoMetricsEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    MetricsSnapshotJson = table.Column<string>(type: "text", nullable: true),
                    MetricsUpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OsInfo = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Architecture = table.Column<string>(type: "text", nullable: true),
                    OsCompatibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    PanelDomain = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    PanelRepoUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PanelBranch = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Servers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Servers_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ActiveIncidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ServerId = table.Column<Guid>(type: "uuid", nullable: false),
                    IncidentKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    FiredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResolvedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActiveIncidents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ActiveIncidents_Servers_ServerId",
                        column: x => x.ServerId,
                        principalTable: "Servers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppUpdateStatuses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ServerId = table.Column<Guid>(type: "uuid", nullable: false),
                    AppName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ImageReference = table.Column<string>(type: "text", nullable: false),
                    LocalDigest = table.Column<string>(type: "text", nullable: true),
                    RemoteDigest = table.Column<string>(type: "text", nullable: true),
                    HasUpdate = table.Column<bool>(type: "boolean", nullable: false),
                    LastCheckedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppUpdateStatuses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppUpdateStatuses_Servers_ServerId",
                        column: x => x.ServerId,
                        principalTable: "Servers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DeployedServices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ServerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ServiceType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    InstanceName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    InstallPath = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    EncryptedConnectionInfo = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ServerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SourceType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "Git"),
                    TemplateId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    DockerImage = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ExtraPortsJson = table.Column<string>(type: "text", nullable: true),
                    RepoUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Branch = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false, defaultValue: "main"),
                    EncryptedGitToken = table.Column<string>(type: "text", nullable: true),
                    DockerfilePath = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false, defaultValue: "Dockerfile"),
                    DeploymentMode = table.Column<string>(type: "text", nullable: false, defaultValue: "Dockerfile"),
                    ComposeFilePath = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ComposeContent = table.Column<string>(type: "text", nullable: true),
                    TargetServiceName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    InternalPort = table.Column<int>(type: "integer", nullable: false, defaultValue: 8080),
                    Domain = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    HostPort = table.Column<int>(type: "integer", nullable: true),
                    EncryptedEnvVars = table.Column<string>(type: "text", nullable: true),
                    LastDeployStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Pending"),
                    LastKnownStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    CachedContainersJson = table.Column<string>(type: "text", nullable: true),
                    StatusUpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CurrentCommitHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    PreviousCommitHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    LastDeployedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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

            migrationBuilder.CreateTable(
                name: "AppBackupPolicies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CronExpression = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, defaultValue: "0 2 * * *"),
                    DestinationIdsJson = table.Column<string>(type: "text", nullable: false, defaultValue: "[]"),
                    RetentionCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 7),
                    IncludeDatabaseDump = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    IncludeVolumes = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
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
                name: "BackupSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    DestinationId = table.Column<Guid>(type: "uuid", nullable: false),
                    TriggerType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ArtifactPath = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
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

            migrationBuilder.CreateTable(
                name: "DeploymentRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WebAppId = table.Column<Guid>(type: "uuid", nullable: true),
                    ServerId = table.Column<Guid>(type: "uuid", nullable: true),
                    AppName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "Git"),
                    CatalogImage = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "InProgress"),
                    CommitHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CommitMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Branch = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Logs = table.Column<string>(type: "text", nullable: false, defaultValue: ""),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeploymentRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeploymentRecords_Servers_ServerId",
                        column: x => x.ServerId,
                        principalTable: "Servers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DeploymentRecords_WebApps_WebAppId",
                        column: x => x.WebAppId,
                        principalTable: "WebApps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIncidents_FiredAtUtc",
                table: "ActiveIncidents",
                column: "FiredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIncidents_ServerId_IncidentKey_ResolvedAtUtc",
                table: "ActiveIncidents",
                columns: new[] { "ServerId", "IncidentKey", "ResolvedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertSettings_OwnerUserId",
                table: "AlertSettings",
                column: "OwnerUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppBackupPolicies_AppId",
                table: "AppBackupPolicies",
                column: "AppId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppUpdateStatuses_ServerId_AppName",
                table: "AppUpdateStatuses",
                columns: new[] { "ServerId", "AppName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_Category",
                table: "AuditLogs",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_CreatedAt",
                table: "AuditLogs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_OwnerUserId_CreatedAt",
                table: "AuditLogs",
                columns: new[] { "OwnerUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_Status",
                table: "AuditLogs",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_AuthTokens_TokenHash",
                table: "AuthTokens",
                column: "TokenHash");

            migrationBuilder.CreateIndex(
                name: "IX_AuthTokens_UserId_Type",
                table: "AuthTokens",
                columns: new[] { "UserId", "Type" });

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

            migrationBuilder.CreateIndex(
                name: "IX_DeployedServices_ServerId_InstanceName",
                table: "DeployedServices",
                columns: new[] { "ServerId", "InstanceName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentRecords_ServerId",
                table: "DeploymentRecords",
                column: "ServerId");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentRecords_StartedAt",
                table: "DeploymentRecords",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentRecords_WebAppId_StartedAt",
                table: "DeploymentRecords",
                columns: new[] { "WebAppId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Servers_OwnerUserId",
                table: "Servers",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_GoogleSub",
                table: "Users",
                column: "GoogleSub",
                unique: true,
                filter: "\"GoogleSub\" IS NOT NULL AND \"GoogleSub\" != ''");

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
                name: "ActiveIncidents");

            migrationBuilder.DropTable(
                name: "AlertSettings");

            migrationBuilder.DropTable(
                name: "AppBackupPolicies");

            migrationBuilder.DropTable(
                name: "AppUpdateStatuses");

            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.DropTable(
                name: "AuthTokens");

            migrationBuilder.DropTable(
                name: "BackupSnapshots");

            migrationBuilder.DropTable(
                name: "DeployedServices");

            migrationBuilder.DropTable(
                name: "DeploymentRecords");

            migrationBuilder.DropTable(
                name: "SystemSettings");

            migrationBuilder.DropTable(
                name: "BackupDestinations");

            migrationBuilder.DropTable(
                name: "WebApps");

            migrationBuilder.DropTable(
                name: "Servers");

            migrationBuilder.DropTable(
                name: "Users");
        }
    }
}
