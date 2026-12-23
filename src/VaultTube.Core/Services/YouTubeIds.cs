using System.Text.RegularExpressions;

namespace VaultTube.Core.Services;

public static partial class YouTubeIds
{
    /// <summary>True for exactly 11 characters of A-Z, a-z, 0-9, "_" and "-".</summary>
    public static bool IsVideoId(string? text) =>
        text is not null && VideoIdRegex().IsMatch(text);

    /// <summary>True for a channel ID: "UC" followed by 22 characters of A-Z, a-z, 0-9, "_" and "-".</summary>
    public static bool IsChannelId(string? text) =>
        text is not null && ChannelIdRegex().IsMatch(text);

    /// <summary>
    /// Like <see cref="IsVideoId"/>, but for text typed into a search box: an 11-letter all-lowercase word
    /// such as "programming" is far more likely to be a search than a real video ID.
    /// </summary>
    public static bool IsLikelyBareId(string? text) =>
        IsVideoId(text) && text!.Any(c => !char.IsLower(c));

    [GeneratedRegex(@"^[A-Za-z0-9_-]{11}\z")]
    private static partial Regex VideoIdRegex();

    [GeneratedRegex(@"^UC[A-Za-z0-9_-]{22}\z")]
    private static partial Regex ChannelIdRegex();
}
