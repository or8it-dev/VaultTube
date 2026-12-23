using System.Globalization;

namespace VaultTube.Core.Services;

/// <summary>Where mpv is in the video, read from the status line VaultTube asks it to print.</summary>
public readonly record struct MpvProgress(double PositionSeconds, double? DurationSeconds)
{
    /// <summary>The text mpv is told to print as its status line.</summary>
    public const string StatusTemplate = "VTPOS ${=time-pos} ${=duration}";

    /// <summary>Reads a "VTPOS 28.5 14390.1" line. Returns false for anything else (such as "(unavailable)").</summary>
    public static bool TryParse(string? line, out MpvProgress progress)
    {
        progress = default;
        if (line is null) return false;

        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "VTPOS") return false;

        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var position) ||
            double.IsNaN(position) || double.IsInfinity(position) || position < 0)
            return false;

        double? duration = null;
        if (parts.Length >= 3 &&
            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) &&
            !double.IsNaN(d) && !double.IsInfinity(d) && d > 0)
            duration = d;

        progress = new MpvProgress(position, duration);
        return true;
    }
}
