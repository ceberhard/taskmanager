using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaskOrganizer.Web.Domain;
using TaskOrganizer.Web.Integrations;
using TaskOrganizer.Web.Services;

namespace TaskOrganizer.Web.Pages;

/// <summary>
/// Post-only endpoint for the actions that are available from more than one page
/// (quick-add, interruption, task buttons, clock). Each handler runs one service call
/// and sends the browser back to where it came from.
/// </summary>
public class ActionsModel : ActionPageModel
{
    private readonly TaskService _tasks;
    private readonly TimeLogService _timeLog;
    private readonly ReferenceImportService _references;
    private readonly ExternalTaskService _external;

    public ActionsModel(TaskService tasks, TimeLogService timeLog, ReferenceImportService references, ExternalTaskService external)
    {
        _tasks = tasks;
        _timeLog = timeLog;
        _references = references;
        _external = external;
    }

    [BindProperty]
    public string? ReturnUrl { get; set; }

    public IActionResult OnGet() => RedirectToPage("/Index");

    /// <summary>
    /// Quick-add. Unlike the other actions, a rejected submission is reported beside the
    /// quick-add box with the typed values put back, so nothing has to be entered twice.
    /// </summary>
    /// <summary>
    /// Quick-add. New tasks land in the Inbox, or in Focus with "focus" ticked. A Slack message link
    /// in the title makes it a Slack task linked to that message (the rest of the text is the title),
    /// sharing the capture's key so the hourly capture never adds it again.
    /// </summary>
    public Task<IActionResult> OnPostAddAsync(string? title, int? projectId, TaskPriority priority, DateOnly? dueDate, double? estimateHours, bool toFocus)
    {
        TaskPriority chosenPriority = priority == 0 ? TaskPriority.Medium : priority;
        TaskLane lane = toFocus ? TaskLane.Focus : TaskLane.Inbox;
        return AddFromQuickAddAsync(async () =>
        {
            List<SlackLink> slackLinks = SlackLink.FindAll(title);
            if (slackLinks.Count > 1)
            {
                throw new DomainRuleException("Paste one Slack link at a time here, or several into the Jira / PR / Slack box.");
            }

            if (slackLinks.Count == 1)
            {
                SlackLink link = slackLinks[0];
                string typedTitle = SlackLink.Remove(title);
                ExternalItem item = new(link.Key, typedTitle.Length > 0 ? typedTitle : link.PlaceholderTitle, link.Url, TaskSource.Slack, projectId, dueDate, chosenPriority, estimateHours) { ToFocus = toFocus };
                ExternalAddResult result = await _external.AddOrGetAsync(item);
                return result.Created
                    ? $"Added to {LaneName(result.Task.Lane)}: {result.Task.Title}"
                    : $"That Slack message is already a task ({TextFormat.Status(result.Task.Status)}{(result.MovedToFocus ? ", now in Focus" : "")}): {result.Task.Title}";
            }

            WorkTask task = await _tasks.AddAsync(new TaskDetails(title, projectId, chosenPriority, dueDate, estimateHours), TaskSource.Manual, lane);
            return $"Added to {LaneName(task.Lane)}: {task.Title}";
        });
    }

    /// <summary>The Interruption button in the quick-add form: uses whatever was typed; lands in the Inbox, or Focus with "focus" ticked.</summary>
    public Task<IActionResult> OnPostInterruptAsync(string? title, int? projectId, TaskPriority priority, DateOnly? dueDate, double? estimateHours, bool toFocus)
    {
        TaskDetails details = new(title, projectId, priority == 0 ? TaskPriority.Medium : priority, dueDate, estimateHours);
        return AddFromQuickAddAsync(async () =>
        {
            WorkTask task = await _tasks.AddInterruptionAsync(details, toFocus ? TaskLane.Focus : TaskLane.Inbox);
            return string.IsNullOrWhiteSpace(title)
                ? $"{task.Title} logged in {LaneName(task.Lane)}. Rename it when you have a moment."
                : $"Interruption logged in {LaneName(task.Lane)}: {task.Title}";
        });
    }

    private static string LaneName(TaskLane lane) => lane == TaskLane.Inbox ? "the Inbox" : Display.Lane(lane);

    /// <summary>The "Jira key, PR number or Slack link" box: each reference typed becomes a task, or says why not.</summary>
    public async Task<IActionResult> OnPostFetchAsync(string? reference, bool toFocus)
    {
        List<ReferenceOutcome> outcomes = new();
        bool ran = await TryRunAsync(async () =>
        {
            outcomes = await _references.ImportAsync(reference, toFocus);
            return null;
        });

        if (ran)
        {
            string summary = string.Join(" ", outcomes.Select(o => o.Message));

            // Nothing added or changed is shown as a problem, so it is not mistaken for success.
            if (outcomes.Any(o => o.Created || o.Changed))
            {
                TempData["Flash"] = summary;
            }
            else
            {
                ShowError(summary);
            }
        }

        return RedirectBack();
    }

    private async Task<IActionResult> AddFromQuickAddAsync(Func<Task<string>> add)
    {
        string? problem = InputProblem();
        if (problem is null)
        {
            try
            {
                TempData["Flash"] = await add();
            }
            catch (DomainRuleException ex)
            {
                problem = ex.Message;
            }
        }

        if (problem is not null)
        {
            QuickAddDraft.Save(TempData, problem, Request.Form);
        }

        return RedirectBack();
    }

    public Task<IActionResult> OnPostEditAsync(int id, string? title, int? projectId, TaskPriority priority, DateOnly? dueDate, double? estimateHours)
    {
        return RunAsync(async () =>
        {
            await _tasks.UpdateDetailsAsync(id, new TaskDetails(title, projectId, priority, dueDate, estimateHours));
            return null;
        });
    }

    public Task<IActionResult> OnPostCompleteAsync(int id) => RunAsync(() => _tasks.CompleteAsync(id));

    public Task<IActionResult> OnPostDropAsync(int id) => RunAsync(() => _tasks.DropAsync(id));

    public Task<IActionResult> OnPostStartAsync(int id) => RunAsync(() => _tasks.StartAsync(id));

    public Task<IActionResult> OnPostPauseAsync(int id) => RunAsync(() => _tasks.PauseAsync(id));

    public Task<IActionResult> OnPostReopenAsync(int id) => RunAsync(() => _tasks.ReopenAsync(id));

    public Task<IActionResult> OnPostDoneForTodayAsync(int id) => RunAsync(() => _tasks.MarkDoneForTodayAsync(id));

    public Task<IActionResult> OnPostReopenToFocusAsync(int id) => RunAsync(() => _tasks.ReopenToFocusAsync(id));

    public Task<IActionResult> OnPostHoldAsync(int id, string? reason, DateOnly? checkBackOn, bool rememberReason)
    {
        return RunAsync(() => _tasks.HoldAsync(id, reason, checkBackOn, rememberReason));
    }

    public Task<IActionResult> OnPostResumeAsync(int id) => RunAsync(() => _tasks.ResumeAsync(id));

    /// <summary>Deleting cannot be undone, so the form must carry an explicit confirmation.</summary>
    public Task<IActionResult> OnPostDeleteAsync(int id, bool confirmDelete)
    {
        return RunAsync(async () =>
        {
            if (!confirmDelete)
            {
                throw new DomainRuleException("Nothing was deleted. Tick the box to confirm.");
            }

            await _tasks.DeleteAsync(id);
            return "Task deleted.";
        });
    }

    public Task<IActionResult> OnPostMoveToAsync(int id, TaskLane lane) => RunAsync(() => _tasks.MoveToLaneAsync(id, lane));

    public Task<IActionResult> OnPostToBacklogAsync(int id) => RunAsync(() => _tasks.ReturnToBacklogAsync(id));

    public Task<IActionResult> OnPostPinNextAsync(int id) => RunAsync(() => _tasks.PinNextAsync(id));

    public Task<IActionResult> OnPostUnpinAsync(int id) => RunAsync(() => _tasks.UnpinAsync(id));

    public Task<IActionResult> OnPostClockInAsync() => RunAsync(() => _timeLog.ClockInAsync());

    public Task<IActionResult> OnPostClockOutAsync()
    {
        return RunAsync(async () =>
        {
            TimeEntry? closed = await _timeLog.ClockOutAsync();
            return closed is null ? "That entry was under a minute long, so it was discarded." : null;
        });
    }

    public Task<IActionResult> OnPostTimeAddAsync(DateOnly date, TimeOnly start, TimeOnly? end, TimeEntryKind? kind)
    {
        return RunAsync(() => _timeLog.AddEntryAsync(date, start, end, kind ?? TimeEntryKind.Work));
    }

    public Task<IActionResult> OnPostTimeUpdateAsync(int id, TimeOnly start, TimeOnly? end, TimeEntryKind? kind)
    {
        return RunAsync(() => _timeLog.UpdateEntryAsync(id, start, end, kind));
    }

    public Task<IActionResult> OnPostTimeDeleteAsync(int id) => RunAsync(() => _timeLog.DeleteEntryAsync(id));

    public Task<IActionResult> OnPostTimeReopenAsync(int id) => RunAsync(() => _timeLog.ReopenEntryAsync(id));

    public Task<IActionResult> OnPostHoursAddAsync(DateOnly date, double hours, TimeEntryKind? kind)
    {
        return RunAsync(() => _timeLog.AddHoursAsync(date, hours, kind ?? TimeEntryKind.Work));
    }

    public Task<IActionResult> OnPostHoursUpdateAsync(int id, double hours, TimeEntryKind? kind)
    {
        return RunAsync(() => _timeLog.UpdateHoursAsync(id, hours, kind));
    }

    private Task<IActionResult> RunAsync(Func<Task> action)
    {
        return RunAsync(async () =>
        {
            await action();
            return null;
        });
    }

    private async Task<IActionResult> RunAsync(Func<Task<string?>> action)
    {
        await TryRunAsync(action);
        return RedirectBack();
    }

    private IActionResult RedirectBack() => LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
}
