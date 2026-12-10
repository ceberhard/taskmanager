using System.Text.RegularExpressions;

namespace TaskOrganizer.Web.Integrations;

/// <summary>
/// A Slack message link ("https://team.slack.com/archives/C0123ABCD/p1700000000123456"), read
/// without asking Slack anything. Its key is the same one the Slack capture uses
/// ("slack:C0123ABCD/1700000000.123456"), so a message added by link is never captured twice.
/// </summary>
public partial record SlackLink(string ChannelId, string MessageTs, string Url)
{
    public string Key => $"slack:{ChannelId}/{MessageTs}";

    /// <summary>Stands in for a title when none was typed; the app cannot read the message itself.</summary>
    public string PlaceholderTitle => $"Slack message in #{ChannelId}";

    /// <summary>Every Slack message link in the text, without duplicates, in the order written.</summary>
    public static List<SlackLink> FindAll(string? text)
    {
        return MessageLinkPattern().Matches(text ?? string.Empty)
            .Select(m => new SlackLink(
                m.Groups["channel"].Value,
                $"{m.Groups["seconds"].Value}.{m.Groups["micro"].Value}",
                m.Value.TrimEnd('.', ',', ';', ')', '>')))
            .DistinctBy(link => link.Key)
            .ToList();
    }

    /// <summary>The text with every Slack message link taken out and spaces tidied.</summary>
    public static string Remove(string? text)
    {
        string without = MessageLinkPattern().Replace(text ?? string.Empty, " ");
        return Regex.Replace(without, @"\s+", " ").Trim();
    }

    [GeneratedRegex(@"https?://[A-Za-z0-9.-]+\.slack\.com/archives/(?<channel>[A-Z0-9]+)/p(?<seconds>\d{10})(?<micro>\d{6})\S*", RegexOptions.IgnoreCase)]
    private static partial Regex MessageLinkPattern();
}
