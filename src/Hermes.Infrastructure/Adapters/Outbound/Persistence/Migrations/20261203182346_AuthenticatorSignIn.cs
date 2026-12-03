using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AuthenticatorSignIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AuthenticatorFailedAttempts",
                table: "users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "AuthenticatorLastTimeStep",
                table: "users",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AuthenticatorLockedUntilUtc",
                table: "users",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuthenticatorPendingSecret",
                table: "users",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "AuthenticatorRecoveryCodes",
                table: "users",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "AuthenticatorSecret",
                table: "users",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "AuthenticatorVersion",
                table: "users",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AuthenticatorFailedAttempts",
                table: "users");

            migrationBuilder.DropColumn(
                name: "AuthenticatorLastTimeStep",
                table: "users");

            migrationBuilder.DropColumn(
                name: "AuthenticatorLockedUntilUtc",
                table: "users");

            migrationBuilder.DropColumn(
                name: "AuthenticatorPendingSecret",
                table: "users");

            migrationBuilder.DropColumn(
                name: "AuthenticatorRecoveryCodes",
                table: "users");

            migrationBuilder.DropColumn(
                name: "AuthenticatorSecret",
                table: "users");

            migrationBuilder.DropColumn(
                name: "AuthenticatorVersion",
                table: "users");
        }
    }
}
