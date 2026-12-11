using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class AddUserAccessFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AuthProvider",
                table: "Users",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Local");

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "Users",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InvitedByInviteId",
                table: "Users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastLoginAt",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            // Backfill: accounts created through Google Sign-In have no password.
            migrationBuilder.Sql(
                "UPDATE \"Users\" SET \"AuthProvider\" = 'Google' WHERE \"GoogleSub\" IS NOT NULL AND \"GoogleSub\" <> '' AND \"PasswordHash\" IS NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_Users_InvitedByInviteId",
                table: "Users",
                column: "InvitedByInviteId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_InviteLinks_InvitedByInviteId",
                table: "Users",
                column: "InvitedByInviteId",
                principalTable: "InviteLinks",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_InviteLinks_InvitedByInviteId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_InvitedByInviteId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AuthProvider",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "InvitedByInviteId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LastLoginAt",
                table: "Users");
        }
    }
}
