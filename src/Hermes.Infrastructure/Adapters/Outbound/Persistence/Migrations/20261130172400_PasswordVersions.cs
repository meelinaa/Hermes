using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Migrations
{
    /// <summary>
    /// Adds <c>users.PasswordVersion</c>, which increases with each new password, and
    /// <c>refresh_tokens.PasswordVersion</c>, with which the session was started. Everything starts with 0, so existing
    /// sessions stay valid.
    /// </summary>
    public partial class PasswordVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PasswordVersion",
                table: "users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PasswordVersion",
                table: "refresh_tokens",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PasswordVersion",
                table: "users");

            migrationBuilder.DropColumn(
                name: "PasswordVersion",
                table: "refresh_tokens");
        }
    }
}
