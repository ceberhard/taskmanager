using Microsoft.EntityFrameworkCore;
using TaskOrganizer.Web.Data;
using TaskOrganizer.Web.Domain;
using TaskOrganizer.Web.Integrations;
using TaskOrganizer.Web.Services;

namespace TaskOrganizer.Tests;

/// <summary>Jira/PR straight into Today, entry hours, re-opening time, keeping a task on hold, and title search.</summary>
public class FeedbackRound6Tests
{
    private static readonly DateTime Monday9am = new(2026, 11, 16, 9, 0, 0);
    private static readonly DateOnly Monday = new(2026, 11, 16);

    private static TimeOnly T(int hour, int minute) => new(hour, minute);

    // ---- Jira and pull requests: Inbox, or straight into Focus ----

    [Fact]
    public async Task A_ticket_added_with_focus_ticked_goes_into_focus_and_one_added_without_it_waits_in_the_inbox()
    {
        // Tickets often arrive as "this is today's problem"; the rest wait to be sorted rather than piling into the day.
        using TestHost host = new(Monday9am);
        await host.ConnectIntegrationsAsync();
        host.JiraServer.AnswerJson("/rest/api/3/issue/ROC-1", FakeHttpHandler.JiraIssueJson("ROC-1", "Urgent one"));
        host.JiraServer.AnswerJson("/rest/api/3/issue/ROC-2", FakeHttpHandler.JiraIssueJson("ROC-2", "Later one"));

        ReferenceOutcome focus = Assert.Single(await host.References.ImportAsync("ROC-1", toFocus: true));
        ReferenceOutcome later = Assert.Single(await host.References.ImportAsync("ROC-2"));

        Assert.StartsWith("Added to Focus", focus.Message);
        Assert.StartsWith("Added to the Inbox", later.Message);
        List<WorkTask> tasks = await host.Db.Tasks.OrderBy(t => t.Id).ToListAsync();
        Assert.Equal(TaskLane.Focus, tasks[0].Lane);
        Assert.Equal(TaskLane.Inbox, tasks[1].Lane);
    }

    [Fact]
    public async Task Adding_an_existing_ticket_with_focus_ticked_moves_it_into_focus_unless_it_is_on_hold()
    {
        using TestHost host = new(Monday9am);
        await host.ConnectIntegrationsAsync();
        host.JiraServer.AnswerJson("/rest/api/3/issue/ROC-1", FakeHttpHandler.JiraIssueJson("ROC-1", "Waiting in the inbox"));
        host.AzureDevOpsServer.AnswerJson("/example-org/_apis/git/pullrequests/7", FakeHttpHandler.PullRequestJson(7, "Parked review", "Sam Example"));
        await host.References.ImportAsync("ROC-1 7");
        WorkTask parked = await host.Db.Tasks.SingleAsync(t => t.Source == TaskSource.PullRequest);
        await host.Tasks.HoldAsync(parked.Id, "NEEDS TESTING", null);

        List<ReferenceOutcome> outcomes = await host.References.ImportAsync("ROC-1 7", toFocus: true);

        Assert.True(outcomes[0].Changed);
        Assert.Contains("now in Focus", outcomes[0].Message);
        Assert.False(outcomes[1].Changed);
        using AppDbContext fresh = host.NewContext();
        Assert.Equal(TaskLane.Focus, (await fresh.Tasks.SingleAsync(t => t.Source == TaskSource.Jira)).Lane);
        Assert.Equal(TaskLane.Inbox, (await fresh.Tasks.SingleAsync(t => t.Source == TaskSource.PullRequest)).Lane);
    }

    // ---- Hours on each entry ----

    [Fact]
    public async Task Each_entry_carries_the_hours_it_adds_to_the_day_and_a_running_one_counts_up_to_now()
    {
        // Seeing each line's hours is how a day's total is checked at a glance.
        using TestHost host = new(new DateTime(2026, 11, 16, 14, 0, 0));
        TimeEntry pto = await host.TimeLog.AddEntryAsync(Monday, T(8, 0), T(12, 0), TimeEntryKind.Pto);
        TimeEntry work = await host.TimeLog.AddEntryAsync(Monday, T(12, 30), T(13, 15));
        TimeEntry running = await host.TimeLog.AddEntryAsync(Monday, T(13, 30), null);

        DayLog day = (await host.TimeLog.GetWeekAsync(Monday)).Days[0];

        Assert.Equal(4, day.EntryHours[pto.Id]);
        Assert.Equal(0.75, day.EntryHours[work.Id]);
        Assert.Equal(0.5, day.EntryHours[running.Id]);
        Assert.Equal(day.TotalHours, day.EntryHours.Values.Sum(), 6);
    }

    // ---- Re-opening the latest entry ----

    [Fact]
    public async Task Todays_most_recently_finished_entry_can_be_reopened_and_runs_on_from_where_it_stopped()
    {
        // Clocking out and being pulled straight back in should be one click, not a new entry and a gap.
        using TestHost host = new(new DateTime(2026, 11, 16, 12, 10, 0));
        await host.TimeLog.AddEntryAsync(Monday, T(8, 0), T(10, 0));
        TimeEntry latest = await host.TimeLog.AddEntryAsync(Monday, T(10, 30), T(12, 0));

        DayLog before = (await host.TimeLog.GetWeekAsync(Monday)).Days[0];
        await host.TimeLog.ReopenEntryAsync(latest.Id);
        DayLog after = (await host.TimeLog.GetWeekAsync(Monday)).Days[0];

        Assert.Equal(latest.Id, before.Reopenable!.Id);
        Assert.Null(after.Reopenable);
        TimeEntry saved = await host.NewContext().TimeEntries.SingleAsync(e => e.Id == latest.Id);
        Assert.Null(saved.EndTime);
        Assert.Equal(T(10, 30), saved.StartTime);
        // 08:00-10:00 is 2 h; the re-opened entry runs 10:30 to now (12:10), 1 h 40 min.
        Assert.Equal(2 + (100.0 / 60), after.TotalHours, 6);
    }

    [Fact]
    public async Task Only_todays_latest_finished_entry_can_be_reopened_and_never_while_another_is_running()
    {
        using TestHost host = new(new DateTime(2026, 11, 17, 9, 0, 0));
        TimeEntry yesterday = await host.TimeLog.AddEntryAsync(Monday, T(8, 0), T(16, 0));
        TimeEntry earlier = await host.TimeLog.AddEntryAsync(Monday.AddDays(1), T(6, 0), T(7, 0));
        TimeEntry latest = await host.TimeLog.AddEntryAsync(Monday.AddDays(1), T(7, 30), T(8, 30));

        await Assert.ThrowsAsync<DomainRuleException>(() => host.TimeLog.ReopenEntryAsync(yesterday.Id));
        await Assert.ThrowsAsync<DomainRuleException>(() => host.TimeLog.ReopenEntryAsync(earlier.Id));
        await host.TimeLog.ClockInAsync();
        await Assert.ThrowsAsync<DomainRuleException>(() => host.TimeLog.ReopenEntryAsync(latest.Id));

        Assert.Equal(1, await host.NewContext().TimeEntries.CountAsync(e => e.EndTime == null));
        Assert.Null((await host.TimeLog.GetWeekAsync(Monday)).Days[0].Reopenable);
    }

    // ---- Title search ----

    [Fact]
    public async Task The_backlog_can_be_narrowed_to_titles_containing_some_text_whatever_the_case()
    {
        using TestHost host = new(Monday9am);
        await host.Tasks.AddAsync(new TaskDetails("ROC-4698: Iterable sync", null, TaskPriority.Medium, null, null));
        await host.Tasks.AddAsync(new TaskDetails("Review the iterable census", null, TaskPriority.High, null, null));
        await host.Tasks.AddAsync(new TaskDetails("Clean up branches", null, TaskPriority.Low, null, null));

        BacklogView iterable = await host.Tasks.GetBacklogAsync(new BacklogFilter(Array.Empty<int>(), Array.Empty<TaskPriority>(), null, "  ITERABLE "));
        BacklogView iterableHigh = await host.Tasks.GetBacklogAsync(new BacklogFilter(Array.Empty<int>(), new[] { TaskPriority.High }, null, "iterable"));
        BacklogView blank = await host.Tasks.GetBacklogAsync(new BacklogFilter(Array.Empty<int>(), Array.Empty<TaskPriority>(), null, "   "));

        Assert.Equal(2, iterable.ShownCount);
        Assert.True(iterable.IsFiltered);
        Assert.Equal(new[] { "Review the iterable census" }, iterableHigh.Groups.SelectMany(g => g.Tasks).Select(t => t.Title));
        Assert.Equal(3, blank.ShownCount);
        Assert.False(blank.IsFiltered);
    }
}
