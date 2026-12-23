using System.Globalization;

namespace VaultTube.Core.Services;

/// <summary>Small helpers that turn raw numbers into text for the UI.</summary>
public static class DisplayFormat
{
    /// <summary>65 becomes "1:05", 3725 becomes "1:02:05". Null or negative becomes "".</summary>
    public static string Duration(double? seconds)
    {
        if (seconds is not { } s || s < 0) return "";

        var t = TimeSpan.FromSeconds(Math.Round(s));
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>1234 becomes "1.2K views", 1500000 becomes "1.5M views". Null becomes "".</summary>
    public static string Views(long? count)
    {
        if (count is not { } c || c < 0) return "";

        double n = c;
        var text = n switch
        {
            >= 1_000_000_000 => (n / 1_000_000_000).ToString("0.#", CultureInfo.InvariantCulture) + "B",
            >= 1_000_000 => (n / 1_000_000).ToString("0.#", CultureInfo.InvariantCulture) + "M",
            >= 1_000 => (n / 1_000).ToString("0.#", CultureInfo.InvariantCulture) + "K",
            _ => n.ToString("0", CultureInfo.InvariantCulture)
        };
        return text + " views";
    }

    /// <summary>"just now", "5 minutes ago", "1 hour ago", "3 days ago", "2 years ago". Null becomes "".</summary>
    public static string RelativeTime(DateTimeOffset? when, DateTimeOffset now)
    {
        if (when is not { } w) return "";

        var span = now - w;
        if (span < TimeSpan.FromMinutes(1)) return "just now";
        if (span < TimeSpan.FromHours(1)) return Plural((int)span.TotalMinutes, "minute");
        if (span < TimeSpan.FromDays(1)) return Plural((int)span.TotalHours, "hour");
        if (span < TimeSpan.FromDays(7)) return Plural((int)span.TotalDays, "day");
        if (span < TimeSpan.FromDays(30)) return Plural((int)(span.TotalDays / 7), "week");
        if (span < TimeSpan.FromDays(365)) return Plural((int)(span.TotalDays / 30), "month");
        return Plural((int)(span.TotalDays / 365), "year");
    }

    private static string Plural(int count, string unit) =>
        count == 1 ? $"1 {unit} ago" : $"{count} {unit}s ago";

    /// <summary>Joins the non-empty parts with a middle dot.</summary>
    public static string Join(params string?[] parts) =>
        string.Join("  ·  ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
