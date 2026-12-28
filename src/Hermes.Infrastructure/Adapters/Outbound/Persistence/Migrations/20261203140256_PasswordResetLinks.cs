using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PasswordResetLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_verification_mails_recipient",
                table: "verification_mails");

            migrationBuilder.DropIndex(
                name: "IX_verification_mails_user",
                table: "verification_mails");

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "verification_mails",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "PasswordResetExpiresAtUtc",
                table: "users",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PasswordResetTokenHash",
                table: "users",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_verification_mails_recipient",
                table: "verification_mails",
                columns: new[] { "Kind", "RecipientHash", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_verification_mails_user",
                table: "verification_mails",
                columns: new[] { "Kind", "UserId", "SentAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_verification_mails_recipient",
                table: "verification_mails");

            migrationBuilder.DropIndex(
                name: "IX_verification_mails_user",
                table: "verification_mails");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "verification_mails");

            migrationBuilder.DropColumn(
                name: "PasswordResetExpiresAtUtc",
                table: "users");

            migrationBuilder.DropColumn(
                name: "PasswordResetTokenHash",
                table: "users");

            migrationBuilder.CreateIndex(
                name: "IX_verification_mails_recipient",
                table: "verification_mails",
                columns: new[] { "RecipientHash", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_verification_mails_user",
                table: "verification_mails",
                columns: new[] { "UserId", "SentAtUtc" });
        }
    }
}
