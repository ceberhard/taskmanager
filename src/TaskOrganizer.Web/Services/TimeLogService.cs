using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TaskOrganizer.Web.Data;
using TaskOrganizer.Web.Domain;

namespace TaskOrganizer.Web.Services;

public record DayLog(DateOnly Date, IReadOnlyList<TimeEntry> Entries, double TotalHours)
{
    /// <summary>Each entry's hours as counted in the day's total, keyed by entry id; a running entry counts up to now.</summary>
    public IReadOnlyDictionary<int, double> EntryHours { get; init; } = new Dictionary<int, double>();

    /// <summary>
    /// The entry that can be re-opened: today's most recently finished one, when nothing is running today.
    /// Null on other days, or when an entry is already running.
    /// </summary>
    public TimeEntry? Reopenable { get; init; }
}

/// <summary>
/// One Monday-to-Sunday week, with the same figures as the old spreadsheet's Overall tab.
/// RolloverInHours is the balance carried in: positive means ahead of goal.
/// </summary>
public record WeekSummary(DateOnly WeekStart, IReadOnlyList<DayLog> Days, double WeeklyTotalHours, double WeeklyGoalHours, double RolloverInHours)
{
    /// <summary>Hours of one kind this week (work, PTO, holiday or sick). Together they make up WeeklyTotalHours.</summary>
    public double HoursFor(TimeEntryKind kind) => Days.SelectMany(d => d.Entries).Where(e => e.Kind == kind).Sum(e => HoursByEntry.GetValueOrDefault(e.Id));

    /// <summary>Each entry's hours as counted in the totals, keyed by entry id.</summary>
    public IReadOnlyDictionary<int, double> HoursByEntry { get; init; } = new Dictionary<int, double>();

    public double WeeklyRemainingHours => WeeklyGoalHours - WeeklyTotalHours;

    public double OverallTotalHours => RolloverInHours + WeeklyTotalHours;

    public double OverallRemainingHours => WeeklyGoalHours - OverallTotalHours;
}

public record ClockStatus(TimeEntry? RunningEntry, TimeEntry? StaleOpenEntry, double TodayHours);

public class TimeLogService
{
    /// <summary>SQLITE_CONSTRAINT: a uniqueness or other constraint rejected the write.</summary>
    private const int SqliteConstraintErrorCode = 19;

    private readonly AppDbContext _db;
    private readonly LocalClock _clock;
    private readonly SettingsService _settings;

    public TimeLogService(AppDbContext db, LocalClock clock, SettingsService settings)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
    }

    public static DateOnly WeekStartOf(DateOnly date)
    {
        int daysSinceMonday = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-daysSinceMonday);
    }

    public async Task<TimeEntry> ClockInAsync()
    {
        TimeEntry entry = new() { Date = _clock.Today };
        ApplyTimes(entry, _clock.TimeOfDayToMinute, null);
        _db.TimeEntries.Add(entry);
        await SaveEntryAsync(entry);
        return entry;
    }

    /// <summary>
    /// Stops the running entry. Returns null when it was started in this same minute:
    /// that is an accidental click, and an entry of no length is discarded rather than kept.
    /// </summary>
    public async Task<TimeEntry?> ClockOutAsync()
    {
        TimeEntry open = await _db.TimeEntries.FirstOrDefaultAsync(e => e.EndTime == null)
            ?? throw new DomainRuleException("There is no running entry to stop.");
        if (open.Date != _clock.Today)
        {
            // Guessing an end time for a forgotten entry would put invented hours in the log.
            throw new DomainRuleException($"The open entry is from {open.Date:yyyy-MM-dd}. Set its end time on the Time page.");
        }

        TimeOnly now = _clock.TimeOfDayToMinute;
        if (now <= open.StartTime)
        {
            _db.TimeEntries.Remove(open);
            await _db.SaveChangesAsync();
            return null;
        }

        ApplyTimes(open, open.StartTime, now);
        await SaveEntryAsync(open);
        return open;
    }

    public async Task<TimeEntry> AddEntryAsync(DateOnly date, TimeOnly start, TimeOnly? end, TimeEntryKind kind = TimeEntryKind.Work)
    {
        TimeEntry entry = new() { Date = date, Kind = RequireKnownKind(kind) };
        ApplyTimes(entry, start, end);
        _db.TimeEntries.Add(entry);
        await SaveEntryAsync(entry);
        return entry;
    }

    /// <summary>
    /// Re-opens today's most recently finished entry so it runs again from where it stopped: for
    /// jumping straight back in. The time since it stopped counts as worked. Only that one entry can
    /// be re-opened, and only while nothing else is running.
    /// </summary>
    public async Task<TimeEntry> ReopenEntryAsync(int id)
    {
        List<TimeEntry> today = await _db.TimeEntries.Where(e => e.Date == _clock.Today).ToListAsync();
        TimeEntry? latest = LatestReopenable(today);
        if (await _db.TimeEntries.AnyAsync(e => e.EndTime == null))
        {
            throw new DomainRuleException("An entry is already running. Stop it before re-opening another.");
        }

        if (latest is null || latest.Id != id)
        {
            throw new DomainRuleException("Only today's most recently finished entry can be re-opened.");
        }

        latest.EndTime = null;
        await SaveEntryAsync(latest);
        return latest;
    }

    /// <summary>The finished entry that ended last, unless one of these entries is still running.</summary>
    private static TimeEntry? LatestReopenable(IReadOnlyCollection<TimeEntry> entries)
    {
        if (entries.Any(e => e.EndTime is null))
        {
            return null;
        }

        // Hours-only entries have no end time of their own to carry on from.
        return entries.Where(e => !e.IsHoursOnly).OrderByDescending(e => e.EndTime).ThenByDescending(e => e.Id).FirstOrDefault();
    }

    /// <summary>Most hours one hours-only entry can hold: a whole day.</summary>
    public const double MaxLoggedHours = 24;

    /// <summary>
    /// Logs time as a number of hours with no start or end ("2 h sick today"). It counts toward the
    /// day and week like any other entry.
    /// </summary>
    public async Task<TimeEntry> AddHoursAsync(DateOnly date, double hours, TimeEntryKind kind = TimeEntryKind.Work)
    {
        TimeEntry entry = new()
        {
            Date = date,
            Kind = RequireKnownKind(kind),
            LoggedHours = RequireLoggableHours(hours),
            StartTime = TimeOnly.MinValue,
            EndTime = TimeOnly.MinValue
        };
        _db.TimeEntries.Add(entry);
        await _db.SaveChangesAsync();
        return entry;
    }

    /// <summary>Corrects the hours and, when one is given, the kind of an hours-only entry.</summary>
    public async Task UpdateHoursAsync(int id, double hours, TimeEntryKind? kind = null)
    {
        TimeEntry entry = await _db.TimeEntries.FindAsync(id) ?? throw new DomainRuleException("Time entry not found.");
        if (!entry.IsHoursOnly)
        {
            throw new DomainRuleException("This entry has start and end times; correct those instead.");
        }

        entry.LoggedHours = RequireLoggableHours(hours);
        if (kind is TimeEntryKind newKind)
        {
            entry.Kind = RequireKnownKind(newKind);
        }

        await _db.SaveChangesAsync();
    }

    private static double RequireLoggableHours(double hours)
    {
        if (!HoursRules.IsValidSize(hours) || hours > MaxLoggedHours)
        {
            throw new DomainRuleException($"Hours are {HoursRules.StepProblem}, and at most {MaxLoggedHours}.");
        }

        return hours;
    }

    /// <summary>Corrects an entry's times and, when one is given, its kind; without a kind it keeps the one it has.</summary>
    public async Task UpdateEntryAsync(int id, TimeOnly start, TimeOnly? end, TimeEntryKind? kind = null)
    {
        TimeEntry entry = await _db.TimeEntries.FindAsync(id) ?? throw new DomainRuleException("Time entry not found.");
        if (entry.IsHoursOnly)
        {
            throw new DomainRuleException("This entry is logged as hours; change the hours instead.");
        }

        if (kind is TimeEntryKind newKind)
        {
            entry.Kind = RequireKnownKind(newKind);
        }

        ApplyTimes(entry, start, end);
        await SaveEntryAsync(entry);
    }

    public async Task DeleteEntryAsync(int id)
    {
        TimeEntry entry = await _db.TimeEntries.FindAsync(id) ?? throw new DomainRuleException("Time entry not found.");
        _db.TimeEntries.Remove(entry);
        await _db.SaveChangesAsync();
    }

    public async Task<ClockStatus> GetClockStatusAsync()
    {
        DateOnly today = _clock.Today;
        List<TimeEntry> relevant = await _db.TimeEntries.Where(e => e.Date == today || e.EndTime == null).ToListAsync();
        TimeEntry? running = relevant.FirstOrDefault(e => e.EndTime is null && e.Date == today);
        TimeEntry? stale = relevant.FirstOrDefault(e => e.EndTime is null && e.Date != today);
        double todayHours = relevant.Where(e => e.Date == today).Sum(DurationHours);
        return new ClockStatus(running, stale, todayHours);
    }

    public async Task<WeekSummary> GetWeekAsync(DateOnly anyDateInWeek)
    {
        DateOnly weekStart = WeekStartOf(anyDateInWeek);
        DateOnly weekEnd = weekStart.AddDays(6);
        AppSettings settings = await _settings.GetAsync();

        List<TimeEntry> entries = await _db.TimeEntries
            .Where(e => e.Date >= weekStart && e.Date <= weekEnd)
            .ToListAsync();

        List<DayLog> days = new();
        for (int offset = 0; offset < 7; offset++)
        {
            DateOnly date = weekStart.AddDays(offset);
            List<TimeEntry> dayEntries = entries.Where(e => e.Date == date).OrderBy(e => e.StartTime).ToList();
            days.Add(new DayLog(date, dayEntries, dayEntries.Sum(DurationHours))
            {
                EntryHours = dayEntries.ToDictionary(e => e.Id, DurationHours),
                Reopenable = date == _clock.Today ? LatestReopenable(dayEntries) : null
            });
        }

        double rolloverIn = await GetRolloverIntoAsync(weekStart, settings);
        return new WeekSummary(weekStart, days, days.Sum(d => d.TotalHours), settings.WeeklyGoalHours, rolloverIn)
        {
            HoursByEntry = entries.ToDictionary(e => e.Id, DurationHours)
        };
    }

    /// <summary>
    /// Hours for one entry. An entry still running today counts up to now; an open entry
    /// from another day counts as zero until its end time is filled in.
    /// </summary>
    private double DurationHours(TimeEntry entry)
    {
        if (entry.LoggedHours is double logged)
        {
            return logged;
        }

        if (entry.EndTime is TimeOnly end)
        {
            return (end - entry.StartTime).TotalHours;
        }

        if (entry.Date == _clock.Today && _clock.TimeOfDayToMinute > entry.StartTime)
        {
            return (_clock.TimeOfDayToMinute - entry.StartTime).TotalHours;
        }

        return 0;
    }

    /// <summary>
    /// Balance carried into a week: the opening balance plus (hours worked - weekly goal) for each
    /// earlier week that has at least one entry. Weeks with nothing logged (leave, or before the
    /// app was in use) are skipped rather than counted as a full week missed.
    /// </summary>
    private async Task<double> GetRolloverIntoAsync(DateOnly weekStart, AppSettings settings)
    {
        DateOnly? firstCountedWeek = settings.RolloverStartDate is DateOnly startDate ? WeekStartOf(startDate) : null;
        if (firstCountedWeek is DateOnly first && weekStart < first)
        {
            return 0;
        }

        List<TimeEntry> earlier = await _db.TimeEntries
            .Where(e => e.Date < weekStart && e.EndTime != null)
            .ToListAsync();

        double balance = settings.OpeningRolloverHours;
        IEnumerable<IGrouping<DateOnly, TimeEntry>> weeks = earlier
            .Where(e => firstCountedWeek is null || e.Date >= firstCountedWeek)
            .GroupBy(e => WeekStartOf(e.Date));
        foreach (IGrouping<DateOnly, TimeEntry> week in weeks)
        {
            balance += week.Sum(DurationHours) - settings.WeeklyGoalHours;
        }

        return balance;
    }

    /// <summary>
    /// Validates and sets an entry's times. Entries may overlap: odd working hours, and days off
    /// with some work anyway, are both normal, and every entry counts in full. Only one entry may be
    /// running at a time; that rule is a database index, checked in SaveEntryAsync.
    /// </summary>
    private static void ApplyTimes(TimeEntry entry, TimeOnly start, TimeOnly? end)
    {
        TimeOnly cleanStart = new(start.Hour, start.Minute);
        TimeOnly? cleanEnd = end is TimeOnly value ? new TimeOnly(value.Hour, value.Minute) : null;
        if (cleanEnd is TimeOnly endTime && endTime <= cleanStart)
        {
            throw new DomainRuleException("End time must be after start time.");
        }

        entry.StartTime = cleanStart;
        entry.EndTime = cleanEnd;
    }

    private static TimeEntryKind RequireKnownKind(TimeEntryKind kind)
    {
        return Enum.IsDefined(kind) ? kind : throw new DomainRuleException("Unknown time entry type.");
    }

    /// <summary>
    /// Saves an entry. "Only one open entry" is enforced by a unique index rather than a
    /// check-then-write, so a double-click on Clock in cannot leave two entries running.
    /// </summary>
    private async Task SaveEntryAsync(TimeEntry entry)
    {
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: SqliteConstraintErrorCode })
        {
            // Drop the rejected change so the context can still be used for the lookup below.
            _db.ChangeTracker.Clear();
            TimeEntry? open = await _db.TimeEntries.FirstOrDefaultAsync(e => e.EndTime == null && e.Id != entry.Id);
            string detail = open is null
                ? "Another entry is already open."
                : $"An entry started {open.Date:yyyy-MM-dd} at {open.StartTime:HH\\:mm} is still open.";
            throw new DomainRuleException($"{detail} Close it first; only one entry can be running.");
        }
    }
}
