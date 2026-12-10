using TaskOrganizer.Web.Domain;

namespace TaskOrganizer.Web.Pages;

/// <summary>Everything the shared task row needs to render one task and its buttons.</summary>
public record TaskRowModel(WorkTask Task, IReadOnlyList<Project> Projects, DateOnly Today, string ReturnUrl, bool ShowProject = true)
{
    /// <summary>
    /// True where the day's work is being done (Today): the main button is then "Done for today",
    /// with plain Done beside it. Elsewhere only plain Done is offered.
    /// </summary>
    public bool OfferDoneForToday { get; init; }

    public bool IsFollowUpDue => Task.Status == WorkTaskStatus.OnHold && Task.HoldCheckBackOn <= Today;

    /// <summary>Working days ahead that "keep on hold" suggests as the next check-back day.</summary>
    public const int KeepOnHoldWorkingDays = 2;

    /// <summary>The next check-back day offered when keeping a due follow-up on hold.</summary>
    public DateOnly SuggestedCheckBack
    {
        get
        {
            DateOnly day = Today;
            for (int added = 0; added < KeepOnHoldWorkingDays;)
            {
                day = day.AddDays(1);
                if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                {
                    added++;
                }
            }

            return day;
        }
    }

    public bool IsPinnedNext => Task.Lane == TaskLane.OnDeck && Task.PinnedNextAtUtc is not null;

    /// <summary>The lanes a workable task can be moved to from where it is, in flow order.</summary>
    public IEnumerable<TaskLane> MoveTargets => Display.Lanes.Where(lane => lane != TaskLane.Inbox && lane != Task.Lane);

    public bool IsOverdue => Task.IsOpen && Task.DueDate < Today;
}
