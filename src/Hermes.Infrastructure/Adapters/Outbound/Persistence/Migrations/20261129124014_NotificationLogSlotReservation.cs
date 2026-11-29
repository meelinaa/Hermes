using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Migrations;

/// <summary>
/// Brings the schema back in line with the EF model:
/// <list type="bullet">
/// <item><c>notification_logs.SentAt</c> becomes nullable, because pending slot reservations have no send time yet.</item>
/// <item>Creates the unique slot-reservation index that guards against duplicate digest deliveries.</item>
/// <item><c>users.Name</c>, <c>users.Email</c> and <c>users.PasswordHash</c> become NOT NULL, matching the non-nullable domain model.</item>
/// </list>
/// </summary>
public partial class NotificationLogSlotReservation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            table: "users",
            keyColumn: "PasswordHash",
            keyValue: null,
            column: "PasswordHash",
            value: "");

        migrationBuilder.AlterColumn<string>(
            name: "PasswordHash",
            table: "users",
            type: "longtext",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "longtext",
            oldNullable: true)
            .Annotation("MySql:CharSet", "utf8mb4")
            .OldAnnotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.UpdateData(
            table: "users",
            keyColumn: "Name",
            keyValue: null,
            column: "Name",
            value: "");

        migrationBuilder.AlterColumn<string>(
            name: "Name",
            table: "users",
            type: "longtext",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "longtext",
            oldNullable: true)
            .Annotation("MySql:CharSet", "utf8mb4")
            .OldAnnotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.UpdateData(
            table: "users",
            keyColumn: "Email",
            keyValue: null,
            column: "Email",
            value: "");

        migrationBuilder.AlterColumn<string>(
            name: "Email",
            table: "users",
            type: "varchar(255)",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "varchar(255)",
            oldNullable: true)
            .Annotation("MySql:CharSet", "utf8mb4")
            .OldAnnotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.AlterColumn<DateTime>(
            name: "SentAt",
            table: "notification_logs",
            type: "datetime(6)",
            nullable: true,
            oldClrType: typeof(DateTime),
            oldType: "datetime(6)");

        // Remove duplicate slot reservations so the unique index can be created.
        // Keeps one row per (UserId, NewsId, Channel, ScheduledSlotUtc): a Sent row if present, otherwise the oldest.
        // Rows with NULL NewsId or ScheduledSlotUtc never conflict in a MySQL unique index and are left untouched.
        migrationBuilder.Sql(
            """
            DELETE dup FROM notification_logs dup
            JOIN notification_logs keep
              ON keep.UserId = dup.UserId
             AND keep.NewsId = dup.NewsId
             AND keep.Channel = dup.Channel
             AND keep.ScheduledSlotUtc = dup.ScheduledSlotUtc
             AND (
                   (keep.Status = 'Sent' AND dup.Status <> 'Sent')
                OR ((keep.Status = 'Sent') = (dup.Status = 'Sent') AND keep.Id < dup.Id)
                 );
            """);

        migrationBuilder.CreateIndex(
            name: "UX_notification_logs_slot_reservation",
            table: "notification_logs",
            columns: new[] { "UserId", "NewsId", "Channel", "ScheduledSlotUtc" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_notification_logs_slot_reservation",
            table: "notification_logs");

        migrationBuilder.AlterColumn<string>(
            name: "PasswordHash",
            table: "users",
            type: "longtext",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "longtext")
            .Annotation("MySql:CharSet", "utf8mb4")
            .OldAnnotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.AlterColumn<string>(
            name: "Name",
            table: "users",
            type: "longtext",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "longtext")
            .Annotation("MySql:CharSet", "utf8mb4")
            .OldAnnotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.AlterColumn<string>(
            name: "Email",
            table: "users",
            type: "varchar(255)",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "varchar(255)")
            .Annotation("MySql:CharSet", "utf8mb4")
            .OldAnnotation("MySql:CharSet", "utf8mb4");

        // Pending reservations have no send time; give them one so the column can be NOT NULL again.
        migrationBuilder.Sql("UPDATE notification_logs SET SentAt = COALESCE(ScheduledSlotUtc, CreatedAtUtc) WHERE SentAt IS NULL;");

        migrationBuilder.AlterColumn<DateTime>(
            name: "SentAt",
            table: "notification_logs",
            type: "datetime(6)",
            nullable: false,
            defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified),
            oldClrType: typeof(DateTime),
            oldType: "datetime(6)",
            oldNullable: true);
    }
}
