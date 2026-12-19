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
                return $"audio {ACodec}{tbr}".Trim();

            var res = Height is { } h ? $"{h}p" : "video";
            var fps = Fps is { } f && f > 30 ? $"{Math.Round(f)}" : "";
            return $"{res}{fps} {Codec}{tbr}".Trim();
        }
    }

    private static bool IsPresent(string? codec) =>
        !string.IsNullOrEmpty(codec) && !codec.Equals("none", StringComparison.OrdinalIgnoreCase);
}
