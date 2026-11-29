using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Migrations;

/// <summary>
/// Adds <c>users.VerificationFailedAttempts</c>, the per-code attempt counter that limits brute-forcing of the
/// six-digit email verification code.
/// </summary>
public partial class UserVerificationAttempts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "VerificationFailedAttempts",
            table: "users",
            type: "int",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "VerificationFailedAttempts",
            table: "users");
    }
}
