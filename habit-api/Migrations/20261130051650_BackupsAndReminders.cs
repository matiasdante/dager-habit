using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Habit.Api.Migrations
{
    /// <inheritdoc />
    public partial class BackupsAndReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LastReminderCount",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "LastReminderMinute",
                table: "Users",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReminderInterval",
                table: "Users",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReminderRepeats",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BackupEveryDays",
                table: "Settings",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BackupMinuteUtc",
                table: "Settings",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastReminderCount",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LastReminderMinute",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ReminderInterval",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ReminderRepeats",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "BackupEveryDays",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "BackupMinuteUtc",
                table: "Settings");
        }
    }
}
