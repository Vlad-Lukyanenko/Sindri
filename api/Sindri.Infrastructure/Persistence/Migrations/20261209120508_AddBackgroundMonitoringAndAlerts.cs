using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddBackgroundMonitoringAndAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsMonitoringEnabled",
                table: "Servers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ActiveIncidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ServerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IncidentKey = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    FiredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ResolvedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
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
                name: "AlertSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    TelegramBotToken = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    TelegramChatId = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    DeadManSwitchUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CheckIntervalSeconds = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 60),
                    DiskThresholdPercent = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 85),
                    CpuThresholdPercent = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 90),
                    RamThresholdPercent = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 90),
                    SustainedMinutes = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 5)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIncidents_FiredAtUtc",
                table: "ActiveIncidents",
                column: "FiredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIncidents_ServerId_IncidentKey_ResolvedAtUtc",
                table: "ActiveIncidents",
                columns: new[] { "ServerId", "IncidentKey", "ResolvedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActiveIncidents");

            migrationBuilder.DropTable(
                name: "AlertSettings");

            migrationBuilder.DropColumn(
                name: "IsMonitoringEnabled",
                table: "Servers");
        }
    }
}
