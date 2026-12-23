using System.Globalization;
using System.Text.RegularExpressions;

namespace VaultTube.Core.Services;

/// <summary>What one line of yt-dlp output tells us. Any field can be null.</summary>
public sealed record DownloadProgress
{
    public double? Percent { get; init; }
    public string? Speed { get; init; }
    public string? Eta { get; init; }

    /// <summary>A new file (or part) started downloading.</summary>
    public string? Destination { get; init; }

    /// <summary>The final merged or extracted file.</summary>
    public string? FinalFile { get; init; }
}

/// <summary>Reads yt-dlp's normal (non-quiet) output lines, e.g. "[download]  12.3% of 100.00MiB at 5.00MiB/s ETA 00:10".</summary>
public static partial class DownloadProgressParser
{
    public static DownloadProgress? Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;

        var text = line.Trim();

        var merged = MergerRegex().Match(text);
        if (merged.Success)
            return new DownloadProgress { FinalFile = merged.Groups[1].Value };

        var extracted = ExtractAudioRegex().Match(text);
        if (extracted.Success)
            return new DownloadProgress { FinalFile = extracted.Groups[1].Value };

        var already = AlreadyRegex().Match(text);
        if (already.Success)
            return new DownloadProgress { FinalFile = already.Groups[1].Value, Percent = 100 };

        var destination = DestinationRegex().Match(text);
        if (destination.Success)
            return new DownloadProgress { Destination = destination.Groups[1].Value };

        var percent = PercentRegex().Match(text);
        if (percent.Success &&
            double.TryParse(percent.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            var speed = SpeedRegex().Match(text);
            var eta = EtaRegex().Match(text);

            return new DownloadProgress
            {
                Percent = Math.Clamp(value, 0, 100),
                Speed = speed.Success ? speed.Groups[1].Value : null,
                Eta = eta.Success ? eta.Groups[1].Value : null
            };
        }

        return null;
    }

    [GeneratedRegex(@"^\[download\]\s+(\d+(?:\.\d+)?)%")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"\sat\s+(\S+/s)")]
    private static partial Regex SpeedRegex();

    [GeneratedRegex(@"ETA\s+(\S+)")]
    private static partial Regex EtaRegex();

    [GeneratedRegex(@"^\[download\] Destination: (.+)$")]
    private static partial Regex DestinationRegex();

    [GeneratedRegex(@"^\[Merger\] Merging formats into ""(.+)""$")]
    private static partial Regex MergerRegex();

    [GeneratedRegex(@"^\[ExtractAudio\] Destination: (.+)$")]
    private static partial Regex ExtractAudioRegex();

    [GeneratedRegex(@"^\[download\] (.+) has already been downloaded")]
    private static partial Regex AlreadyRegex();
}
