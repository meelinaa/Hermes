using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Migrations
{
    /// <summary>
    /// Compares <c>users.Email</c> exactly, so similar addresses can belong to different users, e.g. with "ss" and "ß".
    /// <c>Down</c> fails if there are such addresses, because it would then treat them as equal again.
    /// </summary>
    public partial class ExactEmailAddresses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Hermes always searches for small letters. Users whose address was stored with capital letters could
            // otherwise no longer sign in. This creates no duplicates, because capital letters have made no difference yet.
            migrationBuilder.Sql("UPDATE users SET Email = LOWER(Email)");

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "users",
                type: "varchar(255)",
                nullable: false,
                collation: "utf8mb4_0900_bin",
                oldClrType: typeof(string),
                oldType: "varchar(255)")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "users",
                type: "varchar(255)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldCollation: "utf8mb4_0900_bin")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }
    }
}
