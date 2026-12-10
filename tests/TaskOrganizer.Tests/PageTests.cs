using System.Net;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskOrganizer.Web.Data;
using TaskOrganizer.Web.Domain;
using TaskOrganizer.Web.Services;
using static TaskOrganizer.Tests.AppFactory;

namespace TaskOrganizer.Tests;

public class PageTests
{
    private static Task<int> CountTasksAsync(AppFactory factory)
    {
        return factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.CountAsync());
    }

    /// <summary>Existing work waiting in the backlog, as most tasks are; tests of new arrivals add through the page instead.</summary>
    private static Task<WorkTask> AddTaskAsync(AppFactory factory, string title, TaskPriority priority = TaskPriority.Medium, int? projectId = null)
    {
        return factory.WithServicesAsync(services =>
            services.GetRequiredService<TaskService>().AddAsync(new TaskDetails(title, projectId, priority, null, null), lane: TaskLane.Backlog));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Quick_add_with_no_real_title_saves_nothing_and_says_so_beside_the_box(string title)
    {
        // A task with no title is noise in the backlog and cannot be acted on, so it must never be created,
        // and the rest of what was typed must survive so it does not have to be entered again.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await PostFormAsync(client, "/", "/Actions?handler=Add", new[]
        {
            Field("title", title), Field("priority", "High"), Field("estimateHours", "1.5"), Field("returnUrl", "/Backlog")
        });

        string html = await response.Content.ReadAsStringAsync();
        Assert.Equal(0, await CountTasksAsync(factory));
        Assert.Equal("/Backlog", response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("id=\"quick-add-error\"", html);
        Assert.Contains("Not added: A task needs a title.", html);
        Assert.Contains("name=\"estimateHours\" value=\"1.5\"", html);
        Assert.Contains("<option value=\"High\" selected=\"selected\">", html);
    }

    [Fact]
    public async Task Quick_add_with_a_title_only_creates_the_task_under_exactly_that_title()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();

        await PostFormAsync(client, "/", "/Actions?handler=Add", new[] { Field("title", "  Call the vendor  "), Field("returnUrl", "/") });

        WorkTask saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.SingleAsync());
        Assert.Equal("Call the vendor", saved.Title);
        Assert.Equal(TaskPriority.Medium, saved.Priority);
    }

    [Fact]
    public async Task A_post_without_the_antiforgery_token_is_refused()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.PostAsync("/Actions?handler=Add", new FormUrlEncodedContent(new[] { Field("title", "Forged") }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountTasksAsync(factory));
    }

    [Fact]
    public async Task Time_logged_from_today_is_saved_and_returns_to_today()
    {
        // The point of the Today time section is not having to leave the page to keep the log current.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        string today = factory.Today.ToString("yyyy-MM-dd");

        HttpResponseMessage response = await PostFormAsync(client, "/", "/Actions?handler=TimeAdd", new[]
        {
            Field("date", today), Field("start", "08:00"), Field("end", "09:30"), Field("returnUrl", "/")
        });

        string html = await response.Content.ReadAsStringAsync();
        Assert.Equal("/", response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Time today: <span data-live-time=\"today\">1.5 h</span>", html);
        TimeEntry saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().TimeEntries.SingleAsync());
        Assert.Equal(new TimeOnly(9, 30), saved.EndTime);
    }

    [Fact]
    public async Task The_backlog_address_carries_the_filter_so_the_same_link_reopens_the_same_slice()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        Project alpha = await factory.WithServicesAsync(services => services.GetRequiredService<ProjectService>().AddAsync("Alpha"));
        await AddTaskAsync(factory, "Alpha urgent thing", TaskPriority.High, alpha.Id);
        await AddTaskAsync(factory, "Alpha someday thing", TaskPriority.Low, alpha.Id);
        await AddTaskAsync(factory, "Loose urgent thing", TaskPriority.High);

        string html = await client.GetStringAsync($"/Backlog?Project={alpha.Id}&Priority=High");

        Assert.Contains("Alpha urgent thing", html);
        Assert.DoesNotContain("Alpha someday thing", html);
        Assert.DoesNotContain("Loose urgent thing", html);
        Assert.Contains("showing 1 of 3 open", html);
    }

    [Fact]
    public async Task The_backlog_page_loads_the_script_that_remembers_collapsed_projects()
    {
        // Collapse memory and mass-edit keyboard movement live in this script; a broken link would fail silently in the browser.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();

        string html = await client.GetStringAsync("/Backlog");
        System.Text.RegularExpressions.Match script = System.Text.RegularExpressions.Regex.Match(html, "<script src=\"([^\"]*backlog[^\"]*)\"");
        Assert.True(script.Success, "The Backlog page does not reference the backlog script.");
        HttpResponseMessage response = await client.GetAsync(WebUtility.HtmlDecode(script.Groups[1].Value));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("backlog.collapsedProjects", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Mass_edit_saves_every_changed_row_with_one_post_and_keeps_the_filter()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask first = await AddTaskAsync(factory, "First", TaskPriority.High);
        WorkTask second = await AddTaskAsync(factory, "Second", TaskPriority.High);

        HttpResponseMessage response = await PostFormAsync(client, "/Backlog?Edit=true&Priority=High", "/Backlog?handler=SaveAll", new[]
        {
            Field("Priority", "High"),
            Field("rows[0].Id", first.Id.ToString()), Field("rows[0].Priority", "Critical"), Field("rows[0].DueDate", "2026-12-01"), Field("rows[0].EstimateHours", "2"),
            Field("rows[1].Id", second.Id.ToString()), Field("rows[1].Priority", "High"), Field("rows[1].DueDate", string.Empty), Field("rows[1].EstimateHours", "0.75")
        });

        string html = await response.Content.ReadAsStringAsync();
        Assert.Contains("2 tasks updated.", html);
        Assert.Equal("?Priority=High", response.RequestMessage!.RequestUri!.Query);
        List<WorkTask> saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.OrderBy(t => t.Id).ToListAsync());
        Assert.Equal(TaskPriority.Critical, saved[0].Priority);
        Assert.Equal(new DateOnly(2026, 12, 1), saved[0].DueDate);
        Assert.Equal(2, saved[0].EstimateHours);
        Assert.Equal(0.75, saved[1].EstimateHours);
    }

    [Fact]
    public async Task Mass_edit_handles_several_hundred_tasks_in_one_save()
    {
        // The framework stops reading a form after 1024 values by default, which mass edit passes at about 150 tasks.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        const int taskCount = 300;
        List<int> ids = await factory.WithServicesAsync(async services =>
        {
            TaskService tasks = services.GetRequiredService<TaskService>();
            List<int> created = new();
            for (int number = 1; number <= taskCount; number++)
            {
                created.Add((await tasks.AddAsync(new TaskDetails($"Task {number}", null, TaskPriority.Medium, null, null))).Id);
            }

            return created;
        });
        List<KeyValuePair<string, string>> fields = new();
        for (int index = 0; index < ids.Count; index++)
        {
            fields.Add(Field($"rows[{index}].Id", ids[index].ToString()));
            fields.Add(Field($"rows[{index}].Priority", "Low"));
            fields.Add(Field($"rows[{index}].OriginalPriority", "Medium"));
            fields.Add(Field($"rows[{index}].DueDate", string.Empty));
            fields.Add(Field($"rows[{index}].OriginalDueDate", string.Empty));
            fields.Add(Field($"rows[{index}].EstimateHours", "0.5"));
            fields.Add(Field($"rows[{index}].OriginalEstimateHours", string.Empty));
        }

        HttpResponseMessage response = await PostFormAsync(client, "/Backlog?Edit=true", "/Backlog?handler=SaveAll", fields);

        Assert.Contains($"{taskCount} tasks updated.", await response.Content.ReadAsStringAsync());
        int stillMedium = await factory.WithServicesAsync(services =>
            services.GetRequiredService<AppDbContext>().Tasks.CountAsync(t => t.Priority == TaskPriority.Medium));
        Assert.Equal(0, stillMedium);
    }

    [Fact]
    public async Task A_stale_mass_edit_page_does_not_revert_a_change_made_elsewhere()
    {
        // The Backlog tab can sit open in edit mode while a task is re-prioritised from Today.
        // Saving the old tab must only write the rows that were actually edited in it.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask edited = await AddTaskAsync(factory, "Edited in the stale tab");
        WorkTask changedElsewhere = await AddTaskAsync(factory, "Changed elsewhere");
        await factory.WithServicesAsync(async services =>
        {
            await services.GetRequiredService<TaskService>().UpdateDetailsAsync(
                changedElsewhere.Id, new TaskDetails("Changed elsewhere", null, TaskPriority.Critical, null, 4));
            return true;
        });

        // The form still holds what the page showed when it loaded: both tasks Medium and unsized.
        await PostFormAsync(client, "/Backlog?Edit=true", "/Backlog?handler=SaveAll", new[]
        {
            Field("rows[0].Id", edited.Id.ToString()), Field("rows[0].Priority", "High"), Field("rows[0].OriginalPriority", "Medium"),
            Field("rows[1].Id", changedElsewhere.Id.ToString()), Field("rows[1].Priority", "Medium"), Field("rows[1].OriginalPriority", "Medium")
        });

        List<WorkTask> saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.OrderBy(t => t.Id).ToListAsync());
        Assert.Equal(TaskPriority.High, saved[0].Priority);
        Assert.Equal(TaskPriority.Critical, saved[1].Priority);
        Assert.Equal(4, saved[1].EstimateHours);
        List<TaskFieldChange> history = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().TaskFieldChanges.ToListAsync());
        Assert.DoesNotContain(history, c => c.WorkTaskId == changedElsewhere.Id && c.OldValue == "Critical");
    }

    [Fact]
    public async Task Mass_edit_with_one_bad_row_saves_nothing_and_shows_the_form_again_as_typed()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask good = await AddTaskAsync(factory, "Good row");
        WorkTask bad = await AddTaskAsync(factory, "Bad row");

        HttpResponseMessage response = await PostFormAsync(client, "/Backlog?Edit=true", "/Backlog?handler=SaveAll", new[]
        {
            Field("rows[0].Id", good.Id.ToString()), Field("rows[0].Priority", "Critical"), Field("rows[0].EstimateHours", "2"),
            Field("rows[1].Id", bad.Id.ToString()), Field("rows[1].Priority", "Medium"), Field("rows[1].EstimateHours", "0.1")
        });

        string html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Nothing was saved.", html);
        Assert.Contains("Bad row", html);
        // Losing a column of typed values to one bad row is the tedium mass edit exists to remove.
        Assert.Contains("id=\"mass-edit\"", html);
        Assert.Contains("name=\"rows[0].EstimateHours\" value=\"2\"", html);
        Assert.Contains("name=\"rows[1].EstimateHours\" value=\"0.1\"", html);
        Assert.Contains("<option value=\"Critical\" selected=\"selected\">", html);
        List<WorkTask> saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.ToListAsync());
        Assert.All(saved, t => Assert.Equal(TaskPriority.Medium, t.Priority));
    }

    [Fact]
    public async Task The_time_import_offers_the_rollover_figure_and_only_applies_it_when_asked()
    {
        // The balance drives every week's "overall remaining"; it changes only on an explicit yes.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        using (XLWorkbook workbook = new())
        {
            IXLWorksheet sheet = workbook.AddWorksheet(TimeLogImporter.SheetName);
            sheet.Cell("A3").Value = "Rollover";
            sheet.Cell("D3").Value = 12.5;
            sheet.Cell("A5").Value = new DateTime(2026, 11, 16);
            sheet.Cell("B5").Value = 8 / 24.0;
            sheet.Cell("C5").Value = 12 / 24.0;
            workbook.SaveAs(factory.WorkbookPath);
        }

        HttpResponseMessage imported = await PostFormAsync(client, "/Settings", "/Settings?handler=ImportTime", Array.Empty<KeyValuePair<string, string>>());
        string afterImport = await imported.Content.ReadAsStringAsync();
        double balanceBefore = await factory.WithServicesAsync(async services => (await services.GetRequiredService<SettingsService>().GetAsync()).OpeningRolloverHours);

        HttpResponseMessage applied = await PostFormWithTokenFromAsync(client, afterImport, "/Settings?handler=ApplyRollover", new[] { Field("hours", "12.5") });
        double balanceAfter = await factory.WithServicesAsync(async services => (await services.GetRequiredService<SettingsService>().GetAsync()).OpeningRolloverHours);

        Assert.Contains("Time import finished: 1 entries added", afterImport);
        // Razor encodes the plus sign, so compare against the decoded page text.
        Assert.Contains("Set opening balance to +12.5 h", WebUtility.HtmlDecode(afterImport));
        Assert.Equal(0, balanceBefore);
        Assert.True(applied.IsSuccessStatusCode);
        Assert.Equal(12.5, balanceAfter);
    }

    [Fact]
    public async Task Opening_a_proposal_shows_the_reason_for_each_task_and_changes_nothing()
    {
        // A proposal is only something to look at; the day changes when it is accepted and not before.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "Urgent unsized thing", TaskPriority.Critical);
        await AddTaskAsync(factory, "Ordinary thing", TaskPriority.High);

        string html = WebUtility.HtmlDecode(await client.GetStringAsync("/Suggest?Proposed=true"));

        Assert.Contains("Urgent unsized thing", html);
        Assert.Contains("assumed 1 h", html);
        Assert.Contains("Critical</span>", html);
        Assert.Contains("High priority", html);
        List<WorkTask> saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.ToListAsync());
        Assert.All(saved, task => Assert.NotEqual(TaskLane.Focus, task.Lane));
        Assert.Equal(0, await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().TaskFieldChanges.CountAsync(c => c.OldValue != null)));
    }

    [Fact]
    public async Task Accepting_a_proposal_plans_exactly_the_ticked_tasks_and_returns_to_today()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask kept = await AddTaskAsync(factory, "Kept in the proposal");
        WorkTask removed = await AddTaskAsync(factory, "Unticked");
        WorkTask swappedIn = await AddTaskAsync(factory, "Swapped in");

        HttpResponseMessage response = await PostFormAsync(client, "/Suggest?Proposed=true", "/Suggest?handler=Commit", new[]
        {
            Field("taskIds", kept.Id.ToString()), Field("taskIds", swappedIn.Id.ToString())
        });

        string html = await response.Content.ReadAsStringAsync();
        Assert.Equal("/", response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("2 tasks moved into Focus.", html);
        List<WorkTask> saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.OrderBy(t => t.Id).ToListAsync());
        Assert.Equal(TaskLane.Focus, saved.Single(t => t.Id == kept.Id).Lane);
        Assert.Equal(TaskLane.Focus, saved.Single(t => t.Id == swappedIn.Id).Lane);
        Assert.NotEqual(TaskLane.Focus, saved.Single(t => t.Id == removed.Id).Lane);
        int historyRows = await factory.WithServicesAsync(services =>
            services.GetRequiredService<AppDbContext>().TaskFieldChanges.CountAsync(c => c.Field == TaskField.Lane && c.NewValue == "Focus"));
        Assert.Equal(2, historyRows);
    }

    [Fact]
    public async Task Accepting_a_proposal_that_holds_a_task_closed_meanwhile_plans_nothing_and_returns_to_the_proposal()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask open = await AddTaskAsync(factory, "Still open");
        WorkTask closed = await AddTaskAsync(factory, "Finished meanwhile");
        await factory.WithServicesAsync(async services =>
        {
            await services.GetRequiredService<TaskService>().CompleteAsync(closed.Id);
            return true;
        });

        HttpResponseMessage response = await PostFormAsync(client, "/Suggest?Proposed=true", "/Suggest?handler=Commit", new[]
        {
            Field("Hours", "6"), Field("taskIds", open.Id.ToString()), Field("taskIds", closed.Id.ToString())
        });

        string html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("Nothing was moved.", html);
        Assert.Contains("Finished meanwhile", html);
        Assert.Equal("/Suggest", response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Hours=6", response.RequestMessage.RequestUri.Query);
        WorkTask stillOpen = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.SingleAsync(t => t.Id == open.Id));
        Assert.NotEqual(TaskLane.Focus, stillOpen.Lane);
    }

    [Fact]
    public async Task Suggestion_settings_saved_in_settings_are_used_by_the_next_proposal()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "Unsized thing");

        HttpResponseMessage saved = await PostFormAsync(client, "/Settings", "/Settings?handler=SaveSuggestion", new[]
        {
            Field("focusSharePercent", "50"), Field("assumedUnsizedHours", "2.5"), Field("dueSoonWorkingDays", "5")
        });
        string proposal = await client.GetStringAsync("/Suggest?Proposed=true");

        Assert.Contains("Suggestion settings saved.", await saved.Content.ReadAsStringAsync());
        Assert.Contains("assumed 2.5 h", proposal);
        Assert.Contains("About 50% of the day", proposal);
    }

    [Fact]
    public async Task Hours_that_cannot_be_read_show_an_error_instead_of_a_proposal()
    {
        // Falling back to the default hours silently would give a plan for a day I did not describe.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "Some task");

        string html = await client.GetStringAsync("/Suggest?Proposed=true&Hours=abc");

        Assert.Contains("The hours available could not be read.", html);
        Assert.DoesNotContain("id=\"proposal\"", html);
    }

    [Fact]
    public async Task Hours_outside_a_day_show_the_reason_instead_of_a_proposal()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "Some task");

        string html = await client.GetStringAsync("/Suggest?Proposed=true&Hours=30");

        Assert.Contains("Hours available must be between 0 and 24.", html);
        Assert.DoesNotContain("id=\"proposal\"", html);
    }

    [Fact]
    public async Task Accepting_a_proposal_with_nothing_ticked_plans_nothing_and_says_so()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "Left unticked");

        HttpResponseMessage response = await PostFormAsync(client, "/Suggest?Proposed=true", "/Suggest?handler=Commit", Array.Empty<KeyValuePair<string, string>>());

        Assert.Contains("0 tasks moved into Focus.", await response.Content.ReadAsStringAsync());
        WorkTask saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.SingleAsync());
        Assert.NotEqual(TaskLane.Focus, saved.Lane);
    }

    [Fact]
    public async Task A_selection_that_cannot_be_read_plans_nothing()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask task = await AddTaskAsync(factory, "Real task");

        HttpResponseMessage response = await PostFormAsync(client, "/Suggest?Proposed=true", "/Suggest?handler=Commit", new[]
        {
            Field("taskIds", task.Id.ToString()), Field("taskIds", "not-a-number")
        });

        Assert.Contains("Nothing was planned. The selection could not be read.", await response.Content.ReadAsStringAsync());
        WorkTask saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.SingleAsync());
        Assert.NotEqual(TaskLane.Focus, saved.Lane);
    }

    [Fact]
    public async Task After_a_plan_is_accepted_today_shows_its_hours_and_the_suggest_page_starts_from_its_choices()
    {
        // The proposal said "of 6 h"; Today saying "of 9 h" a moment later would make one of them look wrong.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        Project focus = await factory.WithServicesAsync(services => services.GetRequiredService<ProjectService>().AddAsync("Focus work"));
        WorkTask task = await AddTaskAsync(factory, "Unsized focus task", TaskPriority.Medium, focus.Id);

        HttpResponseMessage accepted = await PostFormAsync(client, $"/Suggest?Proposed=true&Focus={focus.Id}&Hours=6", "/Suggest?handler=Commit", new[]
        {
            Field("Focus", focus.Id.ToString()), Field("Hours", "6"), Field("taskIds", task.Id.ToString()), Field("suggestedIds", task.Id.ToString())
        });
        string today = WebUtility.HtmlDecode(await accepted.Content.ReadAsStringAsync());
        string suggestAgain = await client.GetStringAsync("/Suggest");

        Assert.Contains("Focus 1 h of 6 h available today", today);
        Assert.Contains("includes 1 h assumed for 1 unsized", today);
        Assert.Contains($"name=\"Focus\" value=\"{focus.Id}\" class=\"form-check-input\" checked=\"checked\"", suggestAgain);
        Assert.Contains("name=\"Hours\" value=\"6\"", suggestAgain);
    }

    [Fact]
    public async Task Tasks_left_out_of_a_proposal_are_offered_by_project_with_focus_projects_first()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        Project other = await factory.WithServicesAsync(services => services.GetRequiredService<ProjectService>().AddAsync("Other work"));
        Project focus = await factory.WithServicesAsync(services => services.GetRequiredService<ProjectService>().AddAsync("Focus work"));
        await AddTaskAsync(factory, "Other task", TaskPriority.Medium, other.Id);
        await AddTaskAsync(factory, "Focus task", TaskPriority.Medium, focus.Id);

        string html = await client.GetStringAsync($"/Suggest?Proposed=true&Focus={focus.Id}&Hours=0");

        int focusGroup = html.IndexOf("Focus work <small", StringComparison.Ordinal);
        int otherGroup = html.IndexOf("Other work <small", StringComparison.Ordinal);
        Assert.True(focusGroup > 0 && otherGroup > focusGroup, "The focus project should be listed before the other project in step 3.");
        Assert.Contains("data-initially-open=\"true\"", html);
        Assert.Contains("data-initially-open=\"false\"", html);
    }

    [Fact]
    public async Task An_over_full_day_says_how_far_over_it_is_and_marks_what_does_not_fit()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "First critical thing", TaskPriority.Critical);
        await AddTaskAsync(factory, "Second critical thing", TaskPriority.Critical);
        await AddTaskAsync(factory, "Ordinary thing", TaskPriority.High);

        string html = WebUtility.HtmlDecode(await client.GetStringAsync("/Suggest?Proposed=true&Hours=1"));

        Assert.Contains("Must do (2) · 2 h", html);
        Assert.Contains("Must-do work alone is 1 h over the 1 h available", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "past today's hours"));
        Assert.DoesNotContain("id=\"proposed-tasks\"", html);
    }

    [Fact]
    public async Task Deleting_without_the_confirmation_deletes_nothing()
    {
        // Delete cannot be undone, so a request that does not carry the confirmation must be refused by the server too.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask task = await AddTaskAsync(factory, "Keep me");

        HttpResponseMessage refused = await PostFormAsync(client, "/Backlog", "/Actions?handler=Delete", new[] { Field("id", task.Id.ToString()), Field("returnUrl", "/Backlog") });
        string afterRefusal = await refused.Content.ReadAsStringAsync();
        HttpResponseMessage deleted = await PostFormAsync(client, "/Backlog", "/Actions?handler=Delete", new[]
        {
            Field("id", task.Id.ToString()), Field("confirmDelete", "true"), Field("returnUrl", "/Backlog")
        });

        Assert.Contains("Nothing was deleted.", afterRefusal);
        Assert.Contains("Keep me", afterRefusal);
        Assert.Contains("Task deleted.", await deleted.Content.ReadAsStringAsync());
        Assert.Equal(0, await CountTasksAsync(factory));
    }

    [Fact]
    public async Task The_history_page_lists_status_changes_with_reasons_and_size_changes_in_order()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask task = await AddTaskAsync(factory, "Tracked task");
        await factory.WithServicesAsync(async services =>
        {
            // Each step happens a little later than the one before, as it would in real use.
            TaskService tasks = services.GetRequiredService<TaskService>();
            factory.Clock.Advance(TimeSpan.FromMinutes(10));
            await tasks.UpdateDetailsAsync(task.Id, new TaskDetails("Tracked task", null, TaskPriority.High, null, 2));
            factory.Clock.Advance(TimeSpan.FromMinutes(10));
            await tasks.HoldAsync(task.Id, "COMMENTS POSTED", null);
            factory.Clock.Advance(TimeSpan.FromMinutes(10));
            await tasks.HoldAsync(task.Id, "NEEDS TESTING", null);
            factory.Clock.Advance(TimeSpan.FromMinutes(10));
            await tasks.ResumeAsync(task.Id);
            return true;
        });

        string html = WebUtility.HtmlDecode(await client.GetStringAsync($"/History?id={task.Id}"));
        HttpResponseMessage missing = await client.GetAsync("/History?id=9999");

        int created = html.IndexOf("Created as To do", StringComparison.Ordinal);
        int sized = html.IndexOf("Size (hours): none → 2", StringComparison.Ordinal);
        int held = html.IndexOf("To do → On hold", StringComparison.Ordinal);
        int reasonChanged = html.IndexOf("On hold: reason changed", StringComparison.Ordinal);
        int resumed = html.IndexOf("On hold → To do", StringComparison.Ordinal);
        Assert.True(created > 0 && created < sized && sized < held && held < reasonChanged && reasonChanged < resumed, "History events are missing or out of order.");
        Assert.Contains("COMMENTS POSTED", html);
        Assert.Contains("NEEDS TESTING", html);
        Assert.Contains("Priority: Medium → High", html);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task The_backlog_can_be_narrowed_to_tasks_on_hold_and_shows_why_each_is_held()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "Active thing");
        WorkTask parked = await AddTaskAsync(factory, "Parked thing");
        await factory.WithServicesAsync(async services =>
        {
            await services.GetRequiredService<TaskService>().HoldAsync(parked.Id, "AWAITING FEEDBACK", null);
            return true;
        });

        string html = await client.GetStringAsync("/Backlog?Status=OnHold");

        Assert.Contains("Parked thing", html);
        Assert.Contains("ON HOLD: AWAITING FEEDBACK", html);
        Assert.DoesNotContain("Active thing", html);
        Assert.Contains("showing 1 of 2 open", html);
    }

    [Fact]
    public async Task Hold_reasons_added_in_settings_are_offered_on_every_page_and_can_be_removed()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage added = await PostFormAsync(client, "/Settings", "/Settings?handler=AddHoldReason", new[] { Field("text", "Blocked by release freeze") });
        string backlog = await client.GetStringAsync("/Backlog");
        int id = await factory.WithServicesAsync(async services =>
            (await services.GetRequiredService<HoldReasonService>().ListAsync()).Single(r => r.Text == "Blocked by release freeze").Id);
        await PostFormAsync(client, "/Settings", "/Settings?handler=RemoveHoldReason", new[] { Field("id", id.ToString()) });
        string backlogAfterRemoval = await client.GetStringAsync("/Backlog");

        Assert.Contains("Hold reason added.", await added.Content.ReadAsStringAsync());
        Assert.Contains("<option value=\"Blocked by release freeze\">", backlog);
        Assert.Contains("<option value=\"NEEDS TESTING\">", backlog);
        Assert.DoesNotContain("Blocked by release freeze", backlogAfterRemoval);
    }

    [Theory]
    [InlineData(0, "None in progress")]
    [InlineData(1, "OK")]
    [InlineData(3, "OK")]
    [InlineData(4, "Warning")]
    [InlineData(5, "Warning")]
    [InlineData(6, "Too many")]
    [InlineData(7, "Too many")]
    [InlineData(8, "Danger")]
    [InlineData(20, "Danger")]
    public void The_in_progress_level_follows_the_agreed_bands(int count, string expectedLabel)
    {
        // 1 to 3 is fine, 4 to 5 a warning, 6 to 7 too many, 8 or more danger: the bands Chris chose.
        Assert.Equal(expectedLabel, TaskOrganizer.Web.Pages.Display.InProgressLevel(count).Label);
    }

    [Fact]
    public async Task Time_can_be_logged_and_corrected_as_pto_holiday_or_sick_and_stands_out_on_the_page()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        string today = factory.Today.ToString("yyyy-MM-dd");

        await PostFormAsync(client, "/Time", "/Actions?handler=TimeAdd", new[]
        {
            Field("date", today), Field("start", "08:00"), Field("end", "16:00"), Field("kind", "Pto"), Field("returnUrl", "/Time")
        });
        await PostFormAsync(client, "/Time", "/Actions?handler=TimeAdd", new[]
        {
            Field("date", today), Field("start", "10:00"), Field("end", "11:00"), Field("returnUrl", "/Time")
        });
        TimeEntry pto = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().TimeEntries.SingleAsync(e => e.Kind == TimeEntryKind.Pto));
        await PostFormAsync(client, "/Time", "/Actions?handler=TimeUpdate", new[]
        {
            Field("id", pto.Id.ToString()), Field("start", "08:00"), Field("end", "16:00"), Field("kind", "Sick"), Field("returnUrl", "/Time")
        });
        string html = await client.GetStringAsync("/Time");

        List<TimeEntry> saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().TimeEntries.OrderBy(e => e.StartTime).ToListAsync());
        Assert.Equal(new[] { TimeEntryKind.Sick, TimeEntryKind.Work }, saved.Select(e => e.Kind));
        Assert.Contains("time-entry kind-sick", html);
        Assert.Contains("Weekly total</th><td class=\"text-end\">9 h", html);
        Assert.Contains("Sick 8 h", html);
    }

    [Fact]
    public async Task Every_page_links_an_installable_app_manifest_whose_icons_exist_at_their_stated_sizes()
    {
        // Installing the app as its own window needs a valid manifest and real icons; a missing icon silently blocks the install.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();

        string page = await client.GetStringAsync("/Backlog");
        System.Text.RegularExpressions.Match link = System.Text.RegularExpressions.Regex.Match(page, "<link rel=\"manifest\" href=\"([^\"]+)\"");
        Assert.True(link.Success, "The page does not link a manifest.");
        HttpResponseMessage manifestResponse = await client.GetAsync(WebUtility.HtmlDecode(link.Groups[1].Value));
        using System.Text.Json.JsonDocument manifest = System.Text.Json.JsonDocument.Parse(await manifestResponse.Content.ReadAsStringAsync());
        System.Text.Json.JsonElement root = manifest.RootElement;

        Assert.Equal(HttpStatusCode.OK, manifestResponse.StatusCode);
        Assert.Equal("standalone", root.GetProperty("display").GetString());
        Assert.Equal("/", root.GetProperty("start_url").GetString());
        Assert.Equal("Task Organizer", root.GetProperty("name").GetString());
        List<System.Text.Json.JsonElement> icons = root.GetProperty("icons").EnumerateArray().ToList();
        Assert.Contains(icons, icon => icon.GetProperty("sizes").GetString() == "192x192");
        Assert.Contains(icons, icon => icon.GetProperty("sizes").GetString() == "512x512");
        foreach (System.Text.Json.JsonElement icon in icons)
        {
            byte[] png = await client.GetByteArrayAsync(icon.GetProperty("src").GetString());
            int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
            int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
            Assert.Equal(icon.GetProperty("sizes").GetString(), $"{width}x{height}");
            Assert.Equal(0x89, png[0]);
        }
    }

    [Fact]
    public void The_default_database_lives_in_the_data_folder_outside_the_repository()
    {
        // A published copy and a copy run from the repository must find the same single database.
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.Equal(Path.Combine(localAppData, "TaskOrganizer", "taskorganizer.db"), TaskOrganizer.Web.AppPaths.DefaultDatabasePath);
    }

    [Fact]
    public async Task A_background_form_post_gets_the_redirect_as_data_so_the_window_can_load_it_as_a_normal_page()
    {
        // In the installed app, Edge mishandles a form post that answers with a redirect, so buttons post in the
        // background and then load the result as an ordinary page. A plain post must still redirect as before.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        string html = await client.GetStringAsync("/");
        string token = WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);

        HttpRequestMessage background = new(HttpMethod.Post, "/Actions?handler=Interrupt")
        {
            Content = new FormUrlEncodedContent(new[] { Field("returnUrl", "/Backlog"), Field("__RequestVerificationToken", token) })
        };
        background.Headers.Add("X-Fetch-Submit", "1");
        HttpResponseMessage backgroundResponse = await client.SendAsync(background);
        HttpResponseMessage plainResponse = await client.PostAsync("/Actions?handler=Interrupt",
            new FormUrlEncodedContent(new[] { Field("returnUrl", "/Backlog"), Field("__RequestVerificationToken", token) }));

        Assert.Equal(HttpStatusCode.NoContent, backgroundResponse.StatusCode);
        Assert.Equal("/Backlog", backgroundResponse.Headers.GetValues("X-Redirect-To").Single());
        Assert.Null(backgroundResponse.Headers.Location);
        Assert.Equal(HttpStatusCode.Redirect, plainResponse.StatusCode);
        Assert.Equal(2, await CountTasksAsync(factory));
    }

    [Fact]
    public async Task Each_time_entry_shows_its_hours_and_the_latest_one_offers_re_open()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        string today = factory.Today.ToString("yyyy-MM-dd");
        await PostFormAsync(client, "/", "/Actions?handler=TimeAdd", new[] { Field("date", today), Field("start", "06:00"), Field("end", "08:30"), Field("returnUrl", "/") });
        await PostFormAsync(client, "/", "/Actions?handler=TimeAdd", new[] { Field("date", today), Field("start", "08:45"), Field("end", "09:30"), Field("kind", "Sick"), Field("returnUrl", "/") });

        string html = await client.GetStringAsync("/");
        int latestId = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().TimeEntries.Where(e => e.StartTime == new TimeOnly(8, 45)).Select(e => e.Id).SingleAsync());
        HttpResponseMessage reopened = await PostFormAsync(client, "/", "/Actions?handler=TimeReopen", new[] { Field("id", latestId.ToString()), Field("returnUrl", "/") });

        Assert.Contains(">2.5 h</span>", html);
        Assert.Contains(">0.75 h</span>", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "handler=TimeReopen"));
        Assert.Equal("/", reopened.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Contains("Stop (running since 08:45)", await reopened.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_due_follow_up_can_be_kept_on_hold_with_its_reason_and_a_new_check_back_day_in_one_step()
    {
        // Chasing often ends in "still waiting"; that should not mean retyping the reason or opening the edit panel.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask task = await AddTaskAsync(factory, "Chase the vendor quote");
        await factory.WithServicesAsync(async services =>
        {
            await services.GetRequiredService<TaskService>().HoldAsync(task.Id, "AWAITING FEEDBACK FROM SAM", factory.Today);
            return true;
        });

        string html = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        HttpResponseMessage kept = await PostFormAsync(client, "/", "/Actions?handler=Hold", new[]
        {
            Field("id", task.Id.ToString()), Field("reason", "AWAITING FEEDBACK FROM SAM"), Field("checkBackOn", "2026-11-23"), Field("returnUrl", "/")
        });
        string after = await kept.Content.ReadAsStringAsync();

        Assert.Contains("Still waiting?", html);
        Assert.Contains("value=\"AWAITING FEEDBACK FROM SAM\"", html);
        Assert.Contains("name=\"checkBackOn\" value=\"2026-11-23\"", html);
        Assert.DoesNotContain("Still waiting?", after);
        WorkTask saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.SingleAsync());
        Assert.Equal((WorkTaskStatus.OnHold, new DateOnly(2026, 11, 23)), (saved.Status, saved.HoldCheckBackOn!.Value));
        int holds = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().TaskStatusChanges.CountAsync(c => c.ToStatus == WorkTaskStatus.OnHold));
        Assert.Equal(2, holds);
    }

    [Fact]
    public async Task The_backlog_title_search_is_kept_in_the_address()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "ROC-4698: Iterable sync");
        await AddTaskAsync(factory, "Clean up branches");

        string html = await client.GetStringAsync("/Backlog?Title=iterable");

        Assert.Contains("ROC-4698: Iterable sync", html);
        Assert.DoesNotContain("Clean up branches", html);
        Assert.Contains("name=\"Title\" value=\"iterable\"", html);
        Assert.Contains("showing 1 of 2 open", html);
    }

    [Fact]
    public async Task Hours_can_be_logged_without_times_from_the_page_and_corrected_there()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        string today = factory.Today.ToString("yyyy-MM-dd");

        await PostFormAsync(client, "/", "/Actions?handler=HoursAdd", new[] { Field("date", today), Field("hours", "2"), Field("kind", "Sick"), Field("returnUrl", "/") });
        int id = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().TimeEntries.Select(e => e.Id).SingleAsync());
        HttpResponseMessage corrected = await PostFormAsync(client, "/", "/Actions?handler=HoursUpdate", new[] { Field("id", id.ToString()), Field("hours", "2.5"), Field("kind", "Sick"), Field("returnUrl", "/") });
        string html = await corrected.Content.ReadAsStringAsync();

        Assert.Contains("Time today: <span data-live-time=\"today\">2.5 h</span>", html);
        Assert.Contains("hours, no times", html);
        Assert.DoesNotContain("handler=TimeReopen", html);
    }

    [Fact]
    public async Task The_report_page_shows_the_weeks_figures_charts_and_their_tables()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await AddTaskAsync(factory, "Something to do");
        await factory.WithServicesAsync(async services =>
        {
            await services.GetRequiredService<TimeLogService>().AddHoursAsync(factory.Today, 6);
            return true;
        });

        string html = WebUtility.HtmlDecode(await client.GetStringAsync("/Report"));
        string tenWeeks = await client.GetStringAsync("/Report?range=10");
        string bogusRange = await client.GetStringAsync("/Report?range=999");

        Assert.Contains("(this week)", html);
        Assert.Contains("Hours logged", html);
        Assert.Contains("6 h", html);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "<svg class=\"report-chart\"").Count);
        Assert.Contains("id=\"hours-table\"", html);
        Assert.Contains("id=\"flow-table\"", html);
        Assert.Contains("Week of ", html);
        Assert.Equal(10, System.Text.RegularExpressions.Regex.Matches(tenWeeks.Split("id=\"hours-table\"")[1].Split("</table>")[0], "<tr><td>").Count);
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Matches(bogusRange.Split("id=\"hours-table\"")[1].Split("</table>")[0], "<tr><td>").Count);
    }

    [Theory]
    [InlineData(4, "OK", "text-bg-success")]
    [InlineData(5, "Getting full", "text-bg-warning")]
    [InlineData(8, "Getting full", "text-bg-warning")]
    [InlineData(9, "Too many", "text-bg-danger")]
    public async Task Focus_warns_when_it_holds_more_than_four_tasks_and_turns_red_past_eight(int count, string label, string css)
    {
        // If Focus needs scrolling to see, it has stopped meaning anything.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        await factory.WithServicesAsync(async services =>
        {
            TaskService tasks = services.GetRequiredService<TaskService>();
            for (int number = 1; number <= count; number++)
            {
                await tasks.AddAsync(new TaskDetails($"Focus task {number}", null, TaskPriority.Medium, null, null), lane: TaskLane.Focus);
            }

            return true;
        });

        string html = await client.GetStringAsync("/");

        Assert.Matches($"id=\"focus-indicator\" class=\"badge fs-6 {css}[^>]*>{label}<", html);
        Assert.Contains($"Focus ({count})", html);
    }

    [Fact]
    public async Task Quick_add_lands_in_the_inbox_unless_focus_is_ticked_and_a_slack_link_in_it_makes_a_linked_slack_task()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        string link = "https://example.slack.com/archives/C0123ABCD/p1700000000123456";

        await PostFormAsync(client, "/", "/Actions?handler=Add", new[] { Field("title", "Sort me later"), Field("returnUrl", "/") });
        await PostFormAsync(client, "/", "/Actions?handler=Add", new[] { Field("title", "Do it now"), Field("toFocus", "true"), Field("returnUrl", "/") });
        HttpResponseMessage slack = await PostFormAsync(client, "/", "/Actions?handler=Add", new[] { Field("title", $"Answer the export question {link}"), Field("returnUrl", "/") });
        HttpResponseMessage again = await PostFormAsync(client, "/", "/Actions?handler=Add", new[] { Field("title", link), Field("returnUrl", "/") });

        List<WorkTask> saved = await factory.WithServicesAsync(services => services.GetRequiredService<AppDbContext>().Tasks.OrderBy(t => t.Id).ToListAsync());
        Assert.Equal(new[] { TaskLane.Inbox, TaskLane.Focus, TaskLane.Inbox }, saved.Select(t => t.Lane));
        WorkTask slackTask = saved[2];
        Assert.Equal(("Answer the export question", TaskSource.Slack, link, "slack:C0123ABCD/1700000000.123456"), (slackTask.Title, slackTask.Source, slackTask.ExternalUrl!, slackTask.ImportKey!));
        Assert.Contains("Added to the Inbox: Answer the export question", WebUtility.HtmlDecode(await slack.Content.ReadAsStringAsync()));
        Assert.Contains("That Slack message is already a task", WebUtility.HtmlDecode(await again.Content.ReadAsStringAsync()));
        string today = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        Assert.Contains("Inbox (2)", today);
    }

    [Fact]
    public async Task Each_inbox_task_is_sorted_with_one_click_to_focus_on_deck_or_backlog()
    {
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();
        WorkTask task = await factory.WithServicesAsync(services =>
            services.GetRequiredService<TaskService>().AddAsync(new TaskDetails("Just arrived", null, TaskPriority.Medium, null, null)));

        string html = await client.GetStringAsync("/");
        HttpResponseMessage moved = await PostFormAsync(client, "/", "/Actions?handler=MoveTo", new[] { Field("id", task.Id.ToString()), Field("lane", "OnDeck"), Field("returnUrl", "/") });
        string after = WebUtility.HtmlDecode(await moved.Content.ReadAsStringAsync());

        string inbox = html.Split("id=\"inbox\"")[1].Split("</section>")[0];
        foreach (string lane in new[] { "Focus", "OnDeck", "Backlog" })
        {
            Assert.Contains($"name=\"lane\" value=\"{lane}\"", inbox);
        }

        Assert.DoesNotContain("id=\"inbox\"", after);
        Assert.Contains("On deck (1)", after);
    }
}
