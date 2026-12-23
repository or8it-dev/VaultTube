using System.Text.RegularExpressions;

namespace VaultTube.Core.Services;

/// <summary>What to do with text typed into the "add a channel" box.</summary>
/// <param name="ChannelId">Set when the input already contains the channel ID.</param>
/// <param name="ResolveUrl">Set when yt-dlp must look the channel up (handles and custom URLs).</param>
public sealed record ChannelLookup(string? ChannelId, string? ResolveUrl);

public static partial class ChannelInput
{
    /// <summary>
    /// Accepts a channel ID, an @handle, or a youtube.com channel URL. Returns null for anything else,
    /// so only YouTube addresses are ever handed to yt-dlp.
    /// </summary>
    public static ChannelLookup? Parse(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0) return null;

        if (YouTubeIds.IsChannelId(text))
            return new ChannelLookup(text, null);

        if (HandleRegex().IsMatch(text))
            return new ChannelLookup(null, HandleUrl(text));

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        var host = uri.Host.ToLowerInvariant();
        if (host is not ("youtube.com" or "www.youtube.com" or "m.youtube.com"))
            return null;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;

        var first = Uri.UnescapeDataString(segments[0]);

        if (first.Equals("channel", StringComparison.OrdinalIgnoreCase))
        {
            return segments.Length > 1 && YouTubeIds.IsChannelId(segments[1])
                ? new ChannelLookup(segments[1], null)
                : null;
        }

        if (HandleRegex().IsMatch(first))
            return new ChannelLookup(null, HandleUrl(first));

        if (first.Equals("c", StringComparison.OrdinalIgnoreCase) || first.Equals("user", StringComparison.OrdinalIgnoreCase))
        {
            if (segments.Length < 2) return null;

            var name = Uri.UnescapeDataString(segments[1]);
            return NameRegex().IsMatch(name)
                ? new ChannelLookup(null, $"https://www.youtube.com/{first.ToLowerInvariant()}/{name}/videos")
                : null;
        }

        return null;
    }

    private static string HandleUrl(string handle) => $"https://www.youtube.com/{handle}/videos";

    [GeneratedRegex(@"^@[\w.\-]{3,30}\z")]
    private static partial Regex HandleRegex();

    [GeneratedRegex(@"^[\w.\-]{1,100}\z")]
    private static partial Regex NameRegex();
}
