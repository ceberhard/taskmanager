using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaskOrganizer.Web.Services;

namespace TaskOrganizer.Web.Pages;

public class ReportModel : PageModel
{
    /// <summary>How many weeks the trend charts can show.</summary>
    public static readonly IReadOnlyList<int> RangeChoices = new[] { 5, 10, 26 };

    private readonly WeeklyReportService _reports;
    private readonly LocalClock _clock;

    public ReportModel(WeeklyReportService reports, LocalClock clock)
    {
        _reports = reports;
        _clock = clock;
    }

    /// <summary>Any date in the week to report on. Defaults to the current week.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? Week { get; set; }

    /// <summary>How many weeks the trend charts show, ending with the reported week.</summary>
    [BindProperty(SupportsGet = true)]
    public int Range { get; set; } = 5;

    public WeekReport Report { get; private set; } = null!;
    public IReadOnlyList<WeekTrend> Trend { get; private set; } = Array.Empty<WeekTrend>();
    public ReportChart HoursChart { get; private set; } = null!;
    public ReportChart FlowChart { get; private set; } = null!;
    public bool IsCurrentWeek { get; private set; }

    public (ReportChart Chart, string Title, string Description, string? ReferenceLabel) HoursChartView =>
        (HoursChart, $"Hours logged per week, last {Range} weeks", "Bars per week; the dashed line is the weekly goal.", null);

    public (ReportChart Chart, string Title, string Description, string? ReferenceLabel) FlowChartView =>
        (FlowChart, $"Tasks added and completed per week, last {Range} weeks", "Two bars per week: tasks added, then tasks completed.", null);

    public async Task OnGetAsync()
    {
        if (!RangeChoices.Contains(Range))
        {
            Range = RangeChoices[0];
        }

        DateOnly week = Week ?? _clock.Today;
        Report = await _reports.GetWeekAsync(week);
        Trend = await _reports.GetTrendAsync(week, Range);
        IsCurrentWeek = Report.WeekStart == TimeLogService.WeekStartOf(_clock.Today);

        List<string> labels = Trend.Select(t => t.WeekStart.ToString("d MMM")).ToList();
        int selected = Trend.Count - 1;
        HoursChart = new ReportChart(
            labels,
            new[] { ("hours logged", (IReadOnlyList<double>)Trend.Select(t => t.HoursLogged).ToList()) },
            selected,
            (_, value) => Display.Hours(value),
            reference: Report.Time.WeeklyGoalHours);
        FlowChart = new ReportChart(
            labels,
            new[]
            {
                ("added", (IReadOnlyList<double>)Trend.Select(t => (double)t.Added).ToList()),
                ("completed", (IReadOnlyList<double>)Trend.Select(t => (double)t.Completed).ToList())
            },
            selected,
            (_, value) => ReportChart.Number(value) + (value == 1 ? " task" : " tasks"));
    }

    public string WeekLink(DateOnly week) => Url.Page("/Report", new { week = Display.DateInput(week), range = Range })!;

    public string RangeLink(int range) => Url.Page("/Report", new { week = Display.DateInput(Report.WeekStart), range })!;
}
