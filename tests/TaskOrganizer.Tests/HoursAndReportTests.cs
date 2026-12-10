using Microsoft.EntityFrameworkCore;
using TaskOrganizer.Web.Data;
using TaskOrganizer.Web.Domain;
using TaskOrganizer.Web.Services;

namespace TaskOrganizer.Tests;

/// <summary>Time logged as plain hours, and the weekly report.</summary>
public class HoursAndReportTests
{
    private static readonly DateOnly Monday = new(2026, 11, 16);
    private const int Precision = 6;

    private static TimeOnly T(int hour, int minute) => new(hour, minute);

    // ---- Hours without times ----

    [Fact]
    public async Task Hours_can_be_logged_without_times_and_count_toward_the_day_and_week()
    {
        // "8 hours PTO" is a quantity, not a span; forcing made-up start and end times was the workaround.
        using TestHost host = new(new DateTime(2026, 11, 19, 9, 0, 0));
        TimeEntry pto = await host.TimeLog.AddHoursAsync(Monday, 8, TimeEntryKind.Pto);
        await host.TimeLog.AddHoursAsync(Monday.AddDays(1), 2, TimeEntryKind.Sick);
        await host.TimeLog.AddEntryAsync(Monday.AddDays(1), T(13, 0), T(16, 0));

        WeekSummary week = await host.TimeLog.GetWeekAsync(Monday);

        Assert.True(pto.IsHoursOnly);
        Assert.Equal(8, week.Days[0].TotalHours, Precision);
        Assert.Equal(5, week.Days[1].TotalHours, Precision);
        Assert.Equal(13, week.WeeklyTotalHours, Precision);
        Assert.Equal(8, week.HoursFor(TimeEntryKind.Pto), Precision);
        Assert.Equal(2, week.Days[1].EntryHours.Values.Min(), Precision);
    }

    [Fact]
    public async Task An_hours_only_entry_never_counts_as_running_or_blocks_clocking_in_or_re_opening()
    {
        using TestHost host = new(new DateTime(2026, 11, 16, 9, 0, 0));
        await host.TimeLog.AddEntryAsync(Monday, T(6, 0), T(8, 0));
        await host.TimeLog.AddHoursAsync(Monday, 1.5, TimeEntryKind.Sick);

        ClockStatus status = await host.TimeLog.GetClockStatusAsync();
        DayLog day = (await host.TimeLog.GetWeekAsync(Monday)).Days[0];
        await host.TimeLog.ClockInAsync();

        Assert.Null(status.RunningEntry);
        Assert.Equal(3.5, status.TodayHours, Precision);
        Assert.False(day.Reopenable!.IsHoursOnly);
        Assert.Equal(T(6, 0), day.Reopenable.StartTime);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.1)]
    [InlineData(24.25)]
    [InlineData(-2)]
    public async Task Logged_hours_must_be_quarter_hours_between_a_quarter_hour_and_a_whole_day(double hours)
    {
        using TestHost host = new(new DateTime(2026, 11, 16, 9, 0, 0));

        await Assert.ThrowsAsync<DomainRuleException>(() => host.TimeLog.AddHoursAsync(Monday, hours));
        Assert.Equal(0, await host.Db.TimeEntries.CountAsync());
    }

    [Fact]
    public async Task Hours_only_and_timed_entries_are_each_corrected_their_own_way()
    {
        using TestHost host = new(new DateTime(2026, 11, 16, 9, 0, 0));
        TimeEntry hours = await host.TimeLog.AddHoursAsync(Monday, 8, TimeEntryKind.Pto);
        TimeEntry timed = await host.TimeLog.AddEntryAsync(Monday, T(6, 0), T(8, 0));

        await host.TimeLog.UpdateHoursAsync(hours.Id, 4, TimeEntryKind.Holiday);

        await Assert.ThrowsAsync<DomainRuleException>(() => host.TimeLog.UpdateHoursAsync(timed.Id, 3));
        await Assert.ThrowsAsync<DomainRuleException>(() => host.TimeLog.UpdateEntryAsync(hours.Id, T(9, 0), T(10, 0)));
        TimeEntry saved = await host.NewContext().TimeEntries.SingleAsync(e => e.Id == hours.Id);
        Assert.Equal((4.0, TimeEntryKind.Holiday), (saved.LoggedHours!.Value, saved.Kind));
    }

    // ---- Weekly report ----

    [Fact]
    public async Task The_weekly_report_counts_what_was_added_completed_and_dropped_that_week_and_what_was_left_open()
    {
        // The report is how I see whether a week moved the pile down or up.
        using TestHost host = new(new DateTime(2026, 11, 13, 9, 0, 0));
        WorkTask lastWeek = await host.Tasks.AddAsync(new TaskDetails("Added the Friday before", null, TaskPriority.Medium, null, 2));
        host.Time.SetLocal(new DateTime(2026, 11, 16, 9, 0, 0));
        WorkTask doneThisWeek = await host.Tasks.AddAsync(new TaskDetails("Added and done this week", null, TaskPriority.High, null, 1));
        WorkTask stillOpen = await host.Tasks.AddAsync(new TaskDetails("Added and still open", null, TaskPriority.Medium, null, null));
        WorkTask dropped = await host.Tasks.AddAsync(new TaskDetails("Added and dropped", null, TaskPriority.Low, null, null));
        await host.Tasks.AddInterruptionAsync();
        host.Time.SetLocal(new DateTime(2026, 11, 18, 15, 0, 0));
        await host.Tasks.CompleteAsync(doneThisWeek.Id);
        await host.Tasks.CompleteAsync(lastWeek.Id);
        await host.Tasks.DropAsync(dropped.Id);
        host.Time.SetLocal(new DateTime(2026, 11, 24, 9, 0, 0));
        WorkTask nextWeek = await host.Tasks.AddAsync(new TaskDetails("Added the week after", null, TaskPriority.Medium, null, null));
        await host.TimeLog.AddEntryAsync(Monday, T(8, 0), T(16, 0));
        await host.TimeLog.AddHoursAsync(Monday.AddDays(1), 8, TimeEntryKind.Pto);
        await host.Settings.UpdateAsync(40, 5, null, 9);

        WeekReport report = await host.Reports.GetWeekAsync(Monday.AddDays(3));

        Assert.Equal(Monday, report.WeekStart);
        Assert.Equal(new[] { "Added and done this week", "Added the Friday before" }, report.Completed.Select(t => t.Title));
        Assert.Equal(4, report.Added.Count);
        Assert.Equal(1, report.Interruptions);
        Assert.Equal("Added and dropped", Assert.Single(report.Dropped).Title);
        Assert.Equal(2, report.OpenAtEnd);
        Assert.Equal(-2, report.NetChange);
        Assert.Equal(16, report.Time.WeeklyTotalHours, Precision);
        Assert.Equal(5 + 16 - 40, report.CarryOutHours, Precision);
        Assert.DoesNotContain(report.Added, t => t.Id == nextWeek.Id);
        Assert.DoesNotContain(report.Added, t => t.Id == lastWeek.Id);
    }

    [Fact]
    public async Task The_trend_covers_the_chosen_number_of_weeks_oldest_first_ending_with_the_reported_week()
    {
        using TestHost host = new(new DateTime(2026, 11, 2, 9, 0, 0));
        await host.Tasks.AddAsync(new TaskDetails("Two weeks before", null, TaskPriority.Medium, null, null));
        await host.TimeLog.AddEntryAsync(new DateOnly(2026, 11, 2), T(8, 0), T(12, 0));
        host.Time.SetLocal(new DateTime(2026, 11, 16, 9, 0, 0));
        await host.Tasks.AddAsync(new TaskDetails("This week", null, TaskPriority.Medium, null, null));
        await host.TimeLog.AddHoursAsync(Monday, 7.5);

        List<WeekTrend> trend = await host.Reports.GetTrendAsync(Monday.AddDays(2), 5);

        Assert.Equal(new[] { new DateOnly(2026, 10, 19), new DateOnly(2026, 10, 26), new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 9), Monday }, trend.Select(t => t.WeekStart));
        Assert.Equal(new[] { 0, 0, 1, 0, 1 }, trend.Select(t => t.Added));
        Assert.Equal(new[] { 0.0, 0.0, 4.0, 0.0, 7.5 }, trend.Select(t => t.HoursLogged));
        Assert.Equal(new[] { 0, 0, 1, 1, 2 }, trend.Select(t => t.OpenAtEnd));
    }
}
