namespace TaskOrganizer.Web.Domain;

public class TimeEntry
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }

    /// <summary>Null while the entry is still running.</summary>
    public TimeOnly? EndTime { get; set; }

    /// <summary>
    /// Set for time logged as a number of hours ("8 h PTO") rather than a span. Such an entry has
    /// no meaningful times: StartTime and EndTime are both midnight, and EndTime is set so it never
    /// counts as running.
    /// </summary>
    public double? LoggedHours { get; set; }

    public bool IsHoursOnly => LoggedHours is not null;

    /// <summary>Work unless flagged as PTO, Holiday or Sick time.</summary>
    public TimeEntryKind Kind { get; set; } = TimeEntryKind.Work;
}
