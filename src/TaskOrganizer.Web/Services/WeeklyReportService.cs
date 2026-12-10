using Microsoft.EntityFrameworkCore;
using TaskOrganizer.Web.Data;
using TaskOrganizer.Web.Domain;

namespace TaskOrganizer.Web.Services;

/// <summary>What a week amounted to: time logged and how the pile of work changed.</summary>
public record WeekReport(
    WeekSummary Time,
    IReadOnlyList<WorkTask> Completed,
    IReadOnlyList<WorkTask> Added,
    IReadOnlyList<WorkTask> Dropped,
    int OpenAtEnd)
{
    public DateOnly WeekStart => Time.WeekStart;

    public DateOnly WeekEnd => Time.WeekStart.AddDays(6);

    /// <summary>Balance carried out of the week: in plus this week's hours minus the goal. Positive means ahead.</summary>
    public double CarryOutHours => Time.RolloverInHours + Time.WeeklyTotalHours - Time.WeeklyGoalHours;

    public int Interruptions => Added.Count(t => t.Source == TaskSource.Interruption);

    /// <summary>Tasks finished minus tasks added: above zero the pile shrank, below zero it grew.</summary>
    public int NetChange => Completed.Count - Added.Count;
}

/// <summary>One week's row in the trend chart.</summary>
public record WeekTrend(DateOnly WeekStart, double HoursLogged, double GoalHours, int Added, int Completed, int OpenAtEnd);

/// <summary>Builds the weekly report and the week-by-week trend from the time log and the task history.</summary>
public class WeeklyReportService
{
    private readonly AppDbContext _db;
    private readonly LocalClock _clock;
    private readonly TimeLogService _timeLog;

    public WeeklyReportService(AppDbContext db, LocalClock clock, TimeLogService timeLog)
    {
        _db = db;
        _clock = clock;
        _timeLog = timeLog;
    }

    public async Task<WeekReport> GetWeekAsync(DateOnly anyDateInWeek)
    {
        WeekSummary time = await _timeLog.GetWeekAsync(anyDateInWeek);
        List<WorkTask> tasks = await _db.Tasks.Include(t => t.Project).ToListAsync();
        return Build(time, tasks);
    }

    /// <summary>The given number of weeks, oldest first, ending with the week containing lastWeekDate.</summary>
    public async Task<List<WeekTrend>> GetTrendAsync(DateOnly lastWeekDate, int weeks)
    {
        List<WorkTask> tasks = await _db.Tasks.ToListAsync();
        DateOnly lastWeekStart = TimeLogService.WeekStartOf(lastWeekDate);
        List<WeekTrend> trend = new();
        for (int offset = weeks - 1; offset >= 0; offset--)
        {
            WeekSummary time = await _timeLog.GetWeekAsync(lastWeekStart.AddDays(-7 * offset));
            WeekReport report = Build(time, tasks);
            trend.Add(new WeekTrend(report.WeekStart, time.WeeklyTotalHours, time.WeeklyGoalHours, report.Added.Count, report.Completed.Count, report.OpenAtEnd));
        }

        return trend;
    }

    private WeekReport Build(WeekSummary time, List<WorkTask> tasks)
    {
        DateOnly start = time.WeekStart;
        DateOnly end = start.AddDays(6);
        bool InWeek(DateTime? utc) => utc is DateTime value && _clock.ToLocalDate(value) is DateOnly day && day >= start && day <= end;
        bool ByEnd(DateTime? utc) => utc is DateTime value && _clock.ToLocalDate(value) <= end;

        List<WorkTask> completed = TaskOrdering.ForWork(tasks.Where(t => t.Status == WorkTaskStatus.Completed && InWeek(t.CompletedAtUtc)));
        List<WorkTask> added = TaskOrdering.ForWork(tasks.Where(t => InWeek(t.CreatedAtUtc)));
        List<WorkTask> dropped = TaskOrdering.ForWork(tasks.Where(t => t.Status == WorkTaskStatus.Dropped && InWeek(t.DroppedAtUtc)));

        // Open at the end of the week, as the timestamps show it: created by then, and not finished or dropped by then.
        int openAtEnd = tasks.Count(t => ByEnd(t.CreatedAtUtc)
            && !(t.Status == WorkTaskStatus.Completed && ByEnd(t.CompletedAtUtc))
            && !(t.Status == WorkTaskStatus.Dropped && ByEnd(t.DroppedAtUtc)));

        return new WeekReport(time, completed, added, dropped, openAtEnd);
    }
}
