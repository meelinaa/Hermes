using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Migrations;

/// <summary>
/// Adds <c>verification_mails</c>, which limits verification mails per user and per address. It deliberately has no
/// foreign key to <c>users</c>, so deleting an account does not reset the limit.
/// </summary>
public partial class VerificationMails : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "verification_mails",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                UserId = table.Column<int>(type: "int", nullable: false),
                RecipientHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                SentAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_verification_mails", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateIndex(
            name: "IX_verification_mails_cleanup",
            table: "verification_mails",
            column: "SentAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_verification_mails_recipient",
            table: "verification_mails",
            columns: new[] { "RecipientHash", "SentAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_verification_mails_user",
            table: "verification_mails",
            columns: new[] { "UserId", "SentAtUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "verification_mails");
    }
}
