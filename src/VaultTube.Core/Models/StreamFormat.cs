namespace VaultTube.Core.Models;

public enum VideoCodec
{
    Unknown,
    Av1,
    Vp9,
    H264
}

/// <summary>One entry from yt-dlp's "formats" list.</summary>
public sealed record StreamFormat
{
    public required string FormatId { get; init; }
    public string? Url { get; init; }
    public string? Ext { get; init; }
    public string? Protocol { get; init; }
    public string? VCodec { get; init; }
    public string? ACodec { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public double? Fps { get; init; }
    public double? Tbr { get; init; }
    public string? FormatNote { get; init; }

    /// <summary>Audio language as reported by yt-dlp, such as "en" or "es-US". Null when not reported.</summary>
    public string? Language { get; init; }

    /// <summary>YouTube marks the track the uploader published as "original" (some videos have auto-dubbed tracks).</summary>
    public bool IsOriginalAudio => FormatNote?.Contains("original", StringComparison.OrdinalIgnoreCase) == true;

    public bool IsDefaultAudio => FormatNote?.Contains("default", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Per-stream HTTP headers from yt-dlp. Streams resolved through different YouTube clients can need
    /// different headers (notably the User-Agent), so these are preferred over the video-level headers.
    /// </summary>
    public IReadOnlyDictionary<string, string>? HttpHeaders { get; init; }

    public string? UserAgent =>
        HttpHeaders is not null && HttpHeaders.TryGetValue("User-Agent", out var ua) ? ua : null;

    public bool HasVideo => IsPresent(VCodec);
    public bool HasAudio => IsPresent(ACodec);

    public VideoCodec Codec
    {
        get
        {
            var c = VCodec?.ToLowerInvariant() ?? "";
            if (c.StartsWith("av01")) return VideoCodec.Av1;
            if (c.StartsWith("vp9") || c.StartsWith("vp09")) return VideoCodec.Vp9;
            if (c.StartsWith("avc1") || c.StartsWith("h264")) return VideoCodec.H264;
            return VideoCodec.Unknown;
        }
    }

    /// <summary>Short human-readable description, e.g. "2160p60 Vp9 12500kbps".</summary>
    public string Label
    {
        get
        {
            var tbr = Tbr is { } t ? $" {Math.Round(t)}kbps" : "";
            if (!HasVideo)
                return $"audio {ACodec}{tbr}{(string.IsNullOrWhiteSpace(Language) ? "" : " (" + Language + ")")}".Trim();

            var res = Height is { } h ? $"{h}p" : "video";
            var fps = Fps is { } f && f > 30 ? $"{Math.Round(f)}" : "";
            return $"{res}{fps} {Codec}{tbr}".Trim();
        }
    }

    private static bool IsPresent(string? codec) =>
        !string.IsNullOrEmpty(codec) && !codec.Equals("none", StringComparison.OrdinalIgnoreCase);
}
