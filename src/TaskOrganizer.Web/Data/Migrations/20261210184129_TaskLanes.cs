using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskOrganizer.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class TaskLanes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Lane",
                table: "Tasks",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                defaultValue: "Backlog");

            migrationBuilder.AddColumn<DateTime>(
                name: "PinnedNextAtUtc",
                table: "Tasks",
                type: "TEXT",
                nullable: true);

            // Existing tasks into lanes, as agreed in prompt 6: in-progress and done-for-today work
            // into Focus (the only lane for work in progress); anything planned for a day (today or
            // carried over) into On deck, to be pulled into Focus a few at a time; unfiled Slack
            // captures, which used Unfiled as a holding pen, into the Inbox; everything else stays
            // in the Backlog. Closed tasks keep Backlog; their lane does not matter.
            migrationBuilder.Sql("UPDATE Tasks SET Lane = 'Focus' WHERE Status IN ('InProgress', 'DoneForToday');");
            migrationBuilder.Sql("UPDATE Tasks SET Lane = 'OnDeck' WHERE Lane = 'Backlog' AND Status IN ('ToDo', 'OnHold') AND PlannedFor IS NOT NULL;");
            migrationBuilder.Sql("UPDATE Tasks SET Lane = 'Inbox' WHERE Lane = 'Backlog' AND Status IN ('ToDo', 'OnHold') AND Source = 'Slack' AND ProjectId IS NULL;");

            // Each move is recorded in the task's history, like every later lane change.
            migrationBuilder.Sql(@"INSERT INTO TaskFieldChanges (WorkTaskId, Field, OldValue, NewValue, ChangedAtUtc)
                SELECT Id, 'Lane', NULL, Lane, strftime('%Y-%m-%d %H:%M:%S', 'now') FROM Tasks WHERE Lane <> 'Backlog';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM TaskFieldChanges WHERE Field = 'Lane';");

            migrationBuilder.DropColumn(
                name: "Lane",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "PinnedNextAtUtc",
                table: "Tasks");
        }
    }
}
