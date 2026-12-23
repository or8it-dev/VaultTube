namespace VaultTube.Core.Services;

/// <summary>Turns yt-dlp's stderr into a short message a person can act on.</summary>
public static class YtDlpErrorExplainer
{
    private const string UpdateHint = " Try the Update yt-dlp button.";

    public static string Explain(string? stderr)
    {
        var text = stderr ?? "";

        // Order matters: check the specific cases before the generic ones. "Requested format is not available"
        // has to come before the "is not available" video check below.
        if (Has(text, "Requested format is not available"))
            return "None of the requested formats are available for this video." + UpdateHint;

        if (Has(text, "confirm your age") || Has(text, "age-restricted") || Has(text, "age restricted"))
            return "This video is age-restricted. Playing it needs a signed-in account, which isn't supported yet.";

        if (Has(text, "Private video"))
            return "This video is private.";

        if (Has(text, "members-only") || Has(text, "Join this channel"))
            return "This video is for channel members only.";

        if (Has(text, "Video unavailable") || Has(text, "has been removed") || Has(text, "is not available"))
            return "This video is unavailable (removed, region-blocked or deleted).";

        if (Has(text, "Premieres in") || Has(text, "live event will begin"))
            return "This is an upcoming premiere or live stream that hasn't started yet.";

        if (Has(text, "HTTP Error 429") || Has(text, "Too Many Requests"))
            return "YouTube is rate-limiting requests. Wait a few minutes and try again.";

        if (Has(text, "Sign in to confirm") || Has(text, "not a bot"))
            return "YouTube is asking for a sign-in or bot check. Wait a bit, or update yt-dlp." + UpdateHint;

        if (Has(text, "JavaScript runtime") || Has(text, "n challenge") || Has(text, "EJS") || Has(text, "deno"))
            return "yt-dlp couldn't solve YouTube's JavaScript challenge. Make sure Deno is installed and on your PATH." + UpdateHint;

        if (Has(text, "Temporary failure in name resolution") || Has(text, "getaddrinfo") ||
            Has(text, "Network is unreachable") || Has(text, "timed out"))
            return "Network problem: couldn't reach YouTube. Check your connection.";

        return Fallback(text);
    }

    private static string Fallback(string text)
    {
        var line = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase))
            ?? text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();

        if (string.IsNullOrWhiteSpace(line))
            return "yt-dlp failed without an error message." + UpdateHint;

        line = line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase) ? line[6..].Trim() : line;
        if (line.Length > 220) line = line[..220] + "...";
        return line + UpdateHint;
    }

    private static bool Has(string text, string needle) =>
        text.Contains(needle, StringComparison.OrdinalIgnoreCase);
}
