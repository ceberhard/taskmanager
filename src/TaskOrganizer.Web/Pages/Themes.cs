namespace TaskOrganizer.Web.Pages;

/// <summary>
/// One look for the whole app. Id is the value of the html element's data-theme attribute that
/// themes.css styles; IsDark switches Bootstrap's own components (forms, alerts) to their dark
/// variant; BarColor tints the installed app's title bar; Group is the heading it is listed under.
/// </summary>
public record AppTheme(string Id, string Name, bool IsDark, string BarColor, string Group);

/// <summary>
/// The themes on offer. The choice, the accent colour and the density are kept in the browser,
/// so each browser (and the installed app) remembers its own.
/// </summary>
public static class Themes
{
    public const string DefaultId = "classic";

    /// <summary>Follows the computer's light or dark setting, using the Fluent pair.</summary>
    public const string SystemId = "system";

    public const string Everyday = "Everyday";
    public const string Developer = "Developer favourites";
    public const string Fun = "Just for fun";

    public static readonly IReadOnlyList<AppTheme> All = new[]
    {
        new AppTheme("classic", "Classic", false, "#1d4ed8", Everyday),
        new AppTheme("fluent", "Fluent light", false, "#0f6cbd", Everyday),
        new AppTheme("fluent-dark", "Fluent dark", true, "#1f1f1f", Everyday),
        new AppTheme("clean", "Clean", false, "#ffffff", Everyday),
        new AppTheme("high-contrast", "High contrast", true, "#000000", Everyday),
        new AppTheme("sepia", "Sepia paper", false, "#f4ecd8", Everyday),

        new AppTheme("solarized-light", "Solarized light", false, "#fdf6e3", Developer),
        new AppTheme("solarized-dark", "Solarized dark", true, "#002b36", Developer),
        new AppTheme("nord", "Nord", true, "#2e3440", Developer),
        new AppTheme("dracula", "Dracula", true, "#282a36", Developer),
        new AppTheme("github-light", "GitHub light", false, "#ffffff", Developer),
        new AppTheme("github-dark", "GitHub dark", true, "#0d1117", Developer),

        new AppTheme("cyberpunk", "Cyberpunk", true, "#140a2e", Fun),
        new AppTheme("synthwave", "Synthwave", true, "#241b2f", Fun),
        new AppTheme("vaporwave", "Vaporwave", false, "#ff71ce", Fun),
        new AppTheme("gothic", "Gothic", true, "#1a1215", Fun),
        new AppTheme("steampunk", "Steampunk", true, "#2b1d12", Fun),
        new AppTheme("retro", "Retro", false, "#000080", Fun),
        new AppTheme("terminal", "Terminal", true, "#0c0c0c", Fun),
        new AppTheme("matrix", "Matrix", true, "#000000", Fun),
        new AppTheme("amber", "Amber terminal", true, "#120c02", Fun),
        new AppTheme("blueprint", "Blueprint", true, "#0b3d91", Fun),
        new AppTheme("brutalist", "Neo-brutalist", false, "#ffde59", Fun),
        new AppTheme("holiday", "Holiday", true, "#0f2a1d", Fun)
    };
}
