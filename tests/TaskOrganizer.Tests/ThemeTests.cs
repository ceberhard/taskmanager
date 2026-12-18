using TaskOrganizer.Web.Pages;

namespace TaskOrganizer.Tests;

public class ThemeTests
{
    [Fact]
    public async Task Every_theme_in_the_picker_is_offered_and_has_its_own_styles()
    {
        // A theme listed without styles would silently look like Classic, so each id must be both offered and styled.
        using AppFactory factory = new();
        using HttpClient client = factory.CreateClient();

        string page = await client.GetStringAsync("/");
        string css = await client.GetStringAsync("/css/themes.css");

        Assert.Contains("id=\"appearance\"", page);
        Assert.Contains("value=\"" + Themes.SystemId + "\"", page);
        foreach (AppTheme theme in Themes.All)
        {
            Assert.Contains($"<option value=\"{theme.Id}\">", page);
            if (theme.Id != Themes.DefaultId)
            {
                Assert.Contains($"[data-theme=\"{theme.Id}\"]", css);
            }
        }

        Assert.Equal(Themes.All.Count, Themes.All.Select(t => t.Id).Distinct().Count());
    }
}
