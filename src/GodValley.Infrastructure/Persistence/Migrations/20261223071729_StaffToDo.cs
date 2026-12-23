using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GodValley.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StaffToDo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BookingId",
                table: "WorkTasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OverdueNotifiedAtUtc",
                table: "WorkTasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RemindMinutesBefore",
                table: "WorkTasks",
                type: "integer",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReminderSentAtUtc",
                table: "WorkTasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ServiceId",
                table: "WorkTasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CreatesTask",
                table: "AdditionalServices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_BookingId",
                table: "WorkTasks",
                column: "BookingId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_Status_DueAt",
                table: "WorkTasks",
                columns: new[] { "Status", "DueAt" });

            // Tasks that were already late must not all send an overdue notice on the first start.
            migrationBuilder.Sql("""
                UPDATE "WorkTasks" SET "OverdueNotifiedAtUtc" = now() WHERE "DueAt" <= now() AT TIME ZONE 'Asia/Kathmandu';
                """);
            // Airport transfers need someone to drive, so they start on the to-do list. Changed per service in Settings.
            migrationBuilder.Sql("""
                UPDATE "AdditionalServices" SET "CreatesTask" = true WHERE "Title" ~* '(airport|pick[ -]?up)';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_BookingId",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_Status_DueAt",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "BookingId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "OverdueNotifiedAtUtc",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "RemindMinutesBefore",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "ReminderSentAtUtc",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "ServiceId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "CreatesTask",
                table: "AdditionalServices");
        }
    }
}
