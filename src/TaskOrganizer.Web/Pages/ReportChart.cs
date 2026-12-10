using System.Globalization;

namespace TaskOrganizer.Web.Pages;

/// <summary>One bar: where it sits, how tall, and what its tooltip says.</summary>
public record ChartBar(double X, double Y, double Width, double Height, string Series, string Tooltip, bool IsSelected, string Label);

public record ChartTick(double Y, string Label);

public record ChartCategory(double X, string Label);

/// <summary>
/// Lays out a small vertical bar chart (one or two series per category) in SVG user units, so the
/// view only draws what this computes. One y-axis, starting at zero; bars are anchored to the baseline.
/// </summary>
public class ReportChart
{
    public const double Width = 720;
    public const double Height = 240;
    public const double Left = 44;
    public const double Right = 12;
    public const double Top = 22;
    public const double Bottom = 30;
    private const double BarGap = 2;

    public ReportChart(IReadOnlyList<string> categories, IReadOnlyList<(string Name, IReadOnlyList<double> Values)> series,
        int selectedIndex, Func<string, double, string> describe, double? reference = null)
    {
        double maxValue = Math.Max(series.SelectMany(s => s.Values).DefaultIfEmpty(0).Max(), reference ?? 0);
        double step = NiceStep(maxValue);
        Max = Math.Max(step, Math.Ceiling(maxValue / step) * step);
        for (double value = 0; value <= Max + 1e-9; value += step)
        {
            Ticks.Add(new ChartTick(YFor(value), value.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        double plotWidth = Width - Left - Right;
        double slot = plotWidth / Math.Max(1, categories.Count);
        double groupWidth = Math.Min(slot * 0.7, 28 * series.Count + BarGap * (series.Count - 1));
        double barWidth = (groupWidth - BarGap * (series.Count - 1)) / series.Count;
        int labelEvery = categories.Count > 12 ? 4 : categories.Count > 8 ? 2 : 1;
        for (int index = 0; index < categories.Count; index++)
        {
            double center = Left + slot * (index + 0.5);
            if ((categories.Count - 1 - index) % labelEvery == 0)
            {
                Categories.Add(new ChartCategory(center, categories[index]));
            }

            for (int s = 0; s < series.Count; s++)
            {
                double value = series[s].Values[index];
                double x = center - groupWidth / 2 + s * (barWidth + BarGap);
                double y = YFor(value);
                bool selected = index == selectedIndex;
                string label = value.ToString("0.##", CultureInfo.InvariantCulture);
                string tooltip = $"Week of {categories[index]}: {series[s].Name} {describe(categories[index], value)}";
                Bars.Add(new ChartBar(x, y, barWidth, Baseline - y, series[s].Name, tooltip, selected, label));
            }
        }

        if (reference is double referenceValue)
        {
            ReferenceY = YFor(referenceValue);
        }
    }

    public double Max { get; }

    public double Baseline => Height - Bottom;

    public double? ReferenceY { get; }

    public List<ChartBar> Bars { get; } = new();

    public List<ChartTick> Ticks { get; } = new();

    public List<ChartCategory> Categories { get; } = new();

    /// <summary>SVG path for a bar with 4px rounded top corners and a square base on the baseline.</summary>
    public static string BarPath(ChartBar bar)
    {
        if (bar.Height <= 0)
        {
            return string.Empty;
        }

        double r = Math.Min(4, Math.Min(bar.Width / 2, bar.Height));
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        double right = bar.X + bar.Width;
        double bottom = bar.Y + bar.Height;
        return $"M{F(bar.X)},{F(bottom)} V{F(bar.Y + r)} Q{F(bar.X)},{F(bar.Y)} {F(bar.X + r)},{F(bar.Y)} H{F(right - r)} Q{F(right)},{F(bar.Y)} {F(right)},{F(bar.Y + r)} V{F(bottom)} Z";
    }

    public static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private double YFor(double value) => Baseline - (Height - Top - Bottom) * (Max <= 0 ? 0 : value / Max);

    /// <summary>A round gridline step giving about four lines.</summary>
    private static double NiceStep(double max)
    {
        if (max <= 0)
        {
            return 1;
        }

        double rough = max / 4;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        double[] steps = { 1, 2, 2.5, 5, 10 };
        return steps.Select(s => s * magnitude).First(s => s >= rough);
    }
}
