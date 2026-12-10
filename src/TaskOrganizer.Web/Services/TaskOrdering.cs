using TaskOrganizer.Web.Domain;

namespace TaskOrganizer.Web.Services;

/// <summary>The one order in which open work is listed everywhere: Today, Backlog and suggestions.</summary>
public static class TaskOrdering
{
    /// <summary>Most urgent first, then nearest expected delivery date (undated last), then oldest.</summary>
    public static List<WorkTask> ForWork(IEnumerable<WorkTask> tasks)
    {
        return tasks
            .OrderBy(t => t.Priority)
            .ThenBy(t => t.DueDate ?? DateOnly.MaxValue)
            .ThenBy(t => t.CreatedAtUtc)
            .ToList();
    }

    /// <summary>On deck: tasks pinned next first, in the order they were pinned, then the usual work order.</summary>
    public static List<WorkTask> ForOnDeck(IEnumerable<WorkTask> tasks)
    {
        return tasks
            .OrderBy(t => t.PinnedNextAtUtc ?? DateTime.MaxValue)
            .ThenBy(t => t.Priority)
            .ThenBy(t => t.DueDate ?? DateOnly.MaxValue)
            .ThenBy(t => t.CreatedAtUtc)
            .ToList();
    }
}
