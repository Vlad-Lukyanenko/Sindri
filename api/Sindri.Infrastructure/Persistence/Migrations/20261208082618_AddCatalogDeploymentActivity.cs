using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddCatalogDeploymentActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "WebAppId",
                table: "DeploymentRecords",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<string>(
                name: "Branch",
                table: "DeploymentRecords",
                type: "TEXT",
                maxLength: 120,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 120);

            migrationBuilder.AddColumn<string>(
                name: "AppName",
                table: "DeploymentRecords",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CatalogImage",
                table: "DeploymentRecords",
                type: "TEXT",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ServerId",
                table: "DeploymentRecords",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceType",
                table: "DeploymentRecords",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Git");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentRecords_ServerId",
                table: "DeploymentRecords",
                column: "ServerId");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentRecords_StartedAt",
                table: "DeploymentRecords",
                column: "StartedAt");

            migrationBuilder.AddForeignKey(
                name: "FK_DeploymentRecords_Servers_ServerId",
                table: "DeploymentRecords",
                column: "ServerId",
                principalTable: "Servers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DeploymentRecords_Servers_ServerId",
                table: "DeploymentRecords");

            migrationBuilder.DropIndex(
                name: "IX_DeploymentRecords_ServerId",
                table: "DeploymentRecords");

            migrationBuilder.DropIndex(
                name: "IX_DeploymentRecords_StartedAt",
                table: "DeploymentRecords");

            migrationBuilder.DropColumn(
                name: "AppName",
                table: "DeploymentRecords");

            migrationBuilder.DropColumn(
                name: "CatalogImage",
                table: "DeploymentRecords");

            migrationBuilder.DropColumn(
                name: "ServerId",
                table: "DeploymentRecords");

            migrationBuilder.DropColumn(
                name: "SourceType",
                table: "DeploymentRecords");

            migrationBuilder.AlterColumn<Guid>(
                name: "WebAppId",
                table: "DeploymentRecords",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Branch",
                table: "DeploymentRecords",
                type: "TEXT",
                maxLength: 120,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 120,
                oldNullable: true);
        }
    }
}
