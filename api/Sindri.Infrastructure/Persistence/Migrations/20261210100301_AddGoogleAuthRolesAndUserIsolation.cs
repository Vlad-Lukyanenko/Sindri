using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddGoogleAuthRolesAndUserIsolation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "Users",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AddColumn<string>(
                name: "AvatarUrl",
                table: "Users",
                type: "TEXT",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GoogleSub",
                table: "Users",
                type: "TEXT",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "Users",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "User");

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerUserId",
                table: "Servers",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerUserId",
                table: "AuditLogs",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerUserId",
                table: "AlertSettings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "Users"
                SET "Role" = 'Admin'
                WHERE "Id" = (
                    SELECT "Id"
                    FROM "Users"
                    ORDER BY "CreatedAt" ASC, "Id" ASC
                    LIMIT 1
                )
                AND NOT EXISTS (
                    SELECT 1 FROM "Users" WHERE "Role" = 'Admin'
                );

                UPDATE "Servers"
                SET "OwnerUserId" = (
                    SELECT "Id"
                    FROM "Users"
                    WHERE "Role" = 'Admin'
                    ORDER BY "CreatedAt" ASC, "Id" ASC
                    LIMIT 1
                )
                WHERE EXISTS (SELECT 1 FROM "Users")
                  AND (
                      "OwnerUserId" = '00000000-0000-0000-0000-000000000000'
                      OR NOT EXISTS (SELECT 1 FROM "Users" u WHERE u."Id" = "Servers"."OwnerUserId")
                  );

                UPDATE "AuditLogs"
                SET "OwnerUserId" = COALESCE(
                    (SELECT u."Id" FROM "Users" u WHERE u."Id" = "AuditLogs"."UserId" LIMIT 1),
                    (SELECT u."Id" FROM "Users" u WHERE u."Role" = 'Admin' ORDER BY u."CreatedAt" ASC, u."Id" ASC LIMIT 1)
                )
                WHERE EXISTS (SELECT 1 FROM "Users")
                  AND (
                      "OwnerUserId" = '00000000-0000-0000-0000-000000000000'
                      OR NOT EXISTS (SELECT 1 FROM "Users" u WHERE u."Id" = "AuditLogs"."OwnerUserId")
                  );

                DELETE FROM "AuditLogs"
                WHERE NOT EXISTS (SELECT 1 FROM "Users");

                UPDATE "AlertSettings"
                SET "OwnerUserId" = (
                    SELECT "Id"
                    FROM "Users"
                    WHERE "Role" = 'Admin'
                    ORDER BY "CreatedAt" ASC, "Id" ASC
                    LIMIT 1
                )
                WHERE EXISTS (SELECT 1 FROM "Users")
                  AND "OwnerUserId" IS NULL
                  AND "Id" = (SELECT "Id" FROM "AlertSettings" ORDER BY "Id" ASC LIMIT 1);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Users_GoogleSub",
                table: "Users",
                column: "GoogleSub",
                unique: true,
                filter: "\"GoogleSub\" IS NOT NULL AND \"GoogleSub\" != ''");

            migrationBuilder.CreateIndex(
                name: "IX_Servers_OwnerUserId",
                table: "Servers",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_OwnerUserId_CreatedAt",
                table: "AuditLogs",
                columns: new[] { "OwnerUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertSettings_OwnerUserId",
                table: "AlertSettings",
                column: "OwnerUserId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AlertSettings_Users_OwnerUserId",
                table: "AlertSettings",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_AuditLogs_Users_OwnerUserId",
                table: "AuditLogs",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Servers_Users_OwnerUserId",
                table: "Servers",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AlertSettings_Users_OwnerUserId",
                table: "AlertSettings");

            migrationBuilder.DropForeignKey(
                name: "FK_AuditLogs_Users_OwnerUserId",
                table: "AuditLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_Servers_Users_OwnerUserId",
                table: "Servers");

            migrationBuilder.DropIndex(
                name: "IX_Users_GoogleSub",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Servers_OwnerUserId",
                table: "Servers");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_OwnerUserId_CreatedAt",
                table: "AuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_AlertSettings_OwnerUserId",
                table: "AlertSettings");

            migrationBuilder.DropColumn(
                name: "AvatarUrl",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "GoogleSub",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Role",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "Servers");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "AlertSettings");

            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "Users",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);
        }
    }
}
