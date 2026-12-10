using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TaskOrganizer.Web.Data;
using TaskOrganizer.Web.Domain;
using TaskOrganizer.Web.Integrations;
using TaskOrganizer.Web.Services;

namespace TaskOrganizer.Tests;

/// <summary>Inbox, Focus, On deck and Backlog: the rules for moving work between them, and the Slack link.</summary>
public class LaneTests
{
    private static readonly DateTime Monday9am = new(2026, 11, 16, 9, 0, 0);

    private static Task<WorkTask> AddAsync(TestHost host, string title, TaskLane lane = TaskLane.Backlog, TaskPriority priority = TaskPriority.Medium)
    {
        return host.Tasks.AddAsync(new TaskDetails(title, null, priority, null, null), lane: lane);
    }

    // ---- Focus and work in progress ----

    [Fact]
    public async Task Starting_a_task_moves_it_into_focus_because_focus_is_the_only_lane_for_work_in_progress()
    {
        using TestHost host = new(Monday9am);
        WorkTask task = await AddAsync(host, "Start me", TaskLane.OnDeck);

        await host.Tasks.StartAsync(task.Id);

        Assert.Equal((WorkTaskStatus.InProgress, TaskLane.Focus), (task.Status, task.Lane));
    }

    [Fact]
    public async Task Moving_work_in_progress_out_of_focus_sets_it_back_to_to_do_so_nothing_is_in_progress_outside_focus()
    {
        // Otherwise the in-progress count would include work I had deliberately put aside.
        using TestHost host = new(Monday9am);
        WorkTask task = await AddAsync(host, "Put aside");
        await host.Tasks.StartAsync(task.Id);

        await host.Tasks.MoveToLaneAsync(task.Id, TaskLane.OnDeck);
        TodayView today = await host.Tasks.GetTodayAsync();

        Assert.Equal((WorkTaskStatus.ToDo, TaskLane.OnDeck), (task.Status, task.Lane));
        Assert.Equal(0, today.InProgressCount);
        Assert.Equal(WorkTaskStatus.ToDo, (await host.Tasks.GetStatusHistoryAsync(task.Id)).Last().ToStatus);
    }

    [Fact]
    public async Task A_done_for_today_task_moved_on_deck_in_review_is_open_work_again()
    {
        using TestHost host = new(Monday9am);
        WorkTask task = await AddAsync(host, "Not finished after all", TaskLane.Focus);
        await host.Tasks.MarkDoneForTodayAsync(task.Id);
        host.Time.SetLocal(Monday9am.AddDays(1));

        await host.Tasks.MoveToLaneAsync(task.Id, TaskLane.OnDeck);
        TodayView tuesday = await host.Tasks.GetTodayAsync();

        Assert.Equal((WorkTaskStatus.ToDo, TaskLane.OnDeck), (task.Status, task.Lane));
        Assert.Empty(tuesday.AwaitingReview);
        Assert.Equal(task.Id, Assert.Single(tuesday.OnDeck).Id);
    }

    [Fact]
    public async Task An_unknown_lane_is_refused()
    {
        using TestHost host = new(Monday9am);
        WorkTask task = await AddAsync(host, "Somewhere");

        await Assert.ThrowsAsync<DomainRuleException>(() => host.Tasks.MoveToLaneAsync(task.Id, (TaskLane)42));
        await Assert.ThrowsAsync<DomainRuleException>(() => host.Tasks.AddAsync(new TaskDetails("Nowhere", null, TaskPriority.Medium, null, null), lane: (TaskLane)42));
    }

    [Fact]
    public async Task On_hold_work_shows_on_today_from_the_inbox_focus_or_on_deck_but_not_from_the_backlog()
    {
        // Parked work I have put in play stays visible; parked backlog work would only be clutter.
        using TestHost host = new(Monday9am);
        WorkTask inFocus = await AddAsync(host, "Held in focus", TaskLane.Focus);
        WorkTask inBacklog = await AddAsync(host, "Held in backlog");
        await host.Tasks.HoldAsync(inFocus.Id, "WAITING", null);
        await host.Tasks.HoldAsync(inBacklog.Id, "WAITING", null);

        TodayView today = await host.Tasks.GetTodayAsync();

        Assert.Equal(new[] { "Held in focus" }, today.OnHold.Select(t => t.Title));
        Assert.Empty(today.Focus);
    }

    // ---- On deck and pins ----

    [Fact]
    public async Task On_deck_lists_pinned_tasks_first_in_the_order_pinned_then_the_usual_work_order()
    {
        using TestHost host = new(Monday9am);
        await AddAsync(host, "Critical, not pinned", TaskLane.OnDeck, TaskPriority.Critical);
        WorkTask lowPinnedFirst = await AddAsync(host, "Low, pinned first", TaskLane.OnDeck, TaskPriority.Low);
        WorkTask mediumPinnedSecond = await AddAsync(host, "Medium, pinned second", TaskLane.OnDeck);
        await host.Tasks.PinNextAsync(lowPinnedFirst.Id);
        host.Time.Advance(TimeSpan.FromMinutes(1));
        await host.Tasks.PinNextAsync(mediumPinnedSecond.Id);

        TodayView today = await host.Tasks.GetTodayAsync();

        Assert.Equal(new[] { "Low, pinned first", "Medium, pinned second", "Critical, not pinned" }, today.OnDeck.Select(t => t.Title));
        Assert.Equal(2, today.PinnedCount);
    }

    [Fact]
    public async Task No_more_than_three_tasks_can_be_pinned_next_at_once()
    {
        // Pinning everything would mean nothing comes first.
        using TestHost host = new(Monday9am);
        List<WorkTask> tasks = new();
        for (int number = 1; number <= 4; number++)
        {
            tasks.Add(await AddAsync(host, $"Task {number}", TaskLane.OnDeck));
        }

        for (int index = 0; index < 3; index++)
        {
            await host.Tasks.PinNextAsync(tasks[index].Id);
        }

        DomainRuleException error = await Assert.ThrowsAsync<DomainRuleException>(() => host.Tasks.PinNextAsync(tasks[3].Id));
        await host.Tasks.UnpinAsync(tasks[0].Id);
        await host.Tasks.PinNextAsync(tasks[3].Id);

        Assert.Contains("Up to 3", error.Message);
        Assert.Null(tasks[0].PinnedNextAtUtc);
        Assert.NotNull(tasks[3].PinnedNextAtUtc);
    }

    [Fact]
    public async Task Only_on_deck_tasks_can_be_pinned_and_leaving_on_deck_clears_the_pin()
    {
        using TestHost host = new(Monday9am);
        WorkTask backlog = await AddAsync(host, "In the backlog");
        WorkTask onDeck = await AddAsync(host, "On deck", TaskLane.OnDeck);
        await host.Tasks.PinNextAsync(onDeck.Id);

        await Assert.ThrowsAsync<DomainRuleException>(() => host.Tasks.PinNextAsync(backlog.Id));
        await host.Tasks.MoveToLaneAsync(onDeck.Id, TaskLane.Focus);
        await host.Tasks.MoveToLaneAsync(onDeck.Id, TaskLane.OnDeck);

        Assert.Null(onDeck.PinnedNextAtUtc);
    }

    // ---- Slack links ----

    [Theory]
    [InlineData("https://example.slack.com/archives/C0123ABCD/p1700000000123456", "slack:C0123ABCD/1700000000.123456")]
    [InlineData("see https://example.slack.com/archives/C0123ABCD/p1700000000123456?thread_ts=1699999999.000100&cid=C0123ABCD.", "slack:C0123ABCD/1700000000.123456")]
    public void A_slack_message_link_gives_the_same_key_the_slack_capture_uses(string text, string expectedKey)
    {
        // The capture keys messages as channel/ts; using the same key is what stops one message becoming two tasks.
        SlackLink link = Assert.Single(SlackLink.FindAll(text));

        Assert.Equal(expectedKey, link.Key);
        Assert.Equal("Slack message in #C0123ABCD", link.PlaceholderTitle);
        Assert.DoesNotContain("slack.com", SlackLink.Remove(text));
    }

    [Fact]
    public async Task A_pasted_slack_link_becomes_one_inbox_task_and_the_hourly_capture_finds_it_already_there()
    {
        using TestHost host = new(Monday9am);
        string link = "https://example.slack.com/archives/C0123ABCD/p1700000000123456";

        List<ReferenceOutcome> first = await host.References.ImportAsync(link);
        List<ReferenceOutcome> again = await host.References.ImportAsync(link);
        ExternalAddResult capture = await host.External.AddOrGetAsync(new ExternalItem("slack:C0123ABCD/1700000000.123456", "Captured title", link, TaskSource.Slack));

        WorkTask task = await host.Db.Tasks.SingleAsync();
        Assert.True(Assert.Single(first).Created);
        Assert.False(Assert.Single(again).Created);
        Assert.False(capture.Created);
        Assert.Equal(("Slack message in #C0123ABCD", TaskSource.Slack, TaskLane.Inbox, link), (task.Title, task.Source, task.Lane, task.ExternalUrl));
    }

    [Fact]
    public async Task Slack_links_mix_with_jira_keys_and_their_digits_are_not_read_as_pull_requests()
    {
        using TestHost host = new(Monday9am);
        await host.ConnectIntegrationsAsync();
        host.JiraServer.AnswerJson("/rest/api/3/issue/ROC-1", FakeHttpHandler.JiraIssueJson("ROC-1", "A ticket"));

        List<ReferenceOutcome> outcomes = await host.References.ImportAsync("ROC-1 https://example.slack.com/archives/C0123ABCD/p1700000000123456");

        Assert.Equal(2, outcomes.Count(o => o.Created));
        Assert.Equal(new[] { TaskSource.Jira, TaskSource.Slack }, await host.Db.Tasks.OrderBy(t => t.Id).Select(t => t.Source).ToListAsync());
    }

    // ---- Moving existing data into lanes ----

    [Fact]
    public async Task The_lanes_migration_puts_existing_tasks_where_agreed_and_records_each_move()
    {
        // Agreed in prompt 6: planned or carried-over work to On deck, work in progress and done for
        // today to Focus, unfiled Slack captures to the Inbox, the rest to the Backlog.
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        using AppDbContext db = new(options);
        IMigrator migrator = db.GetService<IMigrator>();
        string previous = db.Database.GetMigrations().Reverse().Skip(1).First();
        await migrator.MigrateAsync(previous);

        string[] rows =
        {
            "('Planned today', 'ToDo', 'Manual', NULL, '2026-12-10')",
            "('Carried over', 'ToDo', 'Manual', NULL, '2026-12-01')",
            "('Started', 'InProgress', 'Manual', NULL, NULL)",
            "('Done for today', 'DoneForToday', 'Manual', NULL, '2026-12-09')",
            "('Held and planned', 'OnHold', 'Manual', NULL, '2026-12-09')",
            "('Unfiled Slack capture', 'ToDo', 'Slack', NULL, NULL)",
            "('Plain backlog', 'ToDo', 'Manual', NULL, NULL)",
            "('Finished', 'Completed', 'Manual', NULL, '2026-12-01')"
        };
        foreach (string row in rows)
        {
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Tasks (Title, Status, Source, ProjectId, PlannedFor, Priority, CreatedAtUtc) SELECT t.*, 'Medium', '2026-12-01 09:00:00' FROM (SELECT " +
                row.Trim('(', ')') + ") t");
        }

        await migrator.MigrateAsync();

        Dictionary<string, TaskLane> lanes = await db.Tasks.ToDictionaryAsync(t => t.Title, t => t.Lane);
        Assert.Equal(TaskLane.OnDeck, lanes["Planned today"]);
        Assert.Equal(TaskLane.OnDeck, lanes["Carried over"]);
        Assert.Equal(TaskLane.Focus, lanes["Started"]);
        Assert.Equal(TaskLane.Focus, lanes["Done for today"]);
        Assert.Equal(TaskLane.OnDeck, lanes["Held and planned"]);
        Assert.Equal(TaskLane.Inbox, lanes["Unfiled Slack capture"]);
        Assert.Equal(TaskLane.Backlog, lanes["Plain backlog"]);
        Assert.Equal(TaskLane.Backlog, lanes["Finished"]);
        Assert.Equal(6, await db.TaskFieldChanges.CountAsync(c => c.Field == TaskField.Lane && c.OldValue == null));
        Assert.Equal(8, await db.Tasks.CountAsync());
    }
}
