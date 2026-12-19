namespace VaultTube.Core.Models;

public enum CodecPreference
{
    /// <summary>VP9 first, then AV1, then H.264 (VP9 decodes well on most GPUs).</summary>
    Auto,
    Av1,
    Vp9,
    H264
}

/// <summary>
/// Frame-rate smoothing. YouTube serves at most 60fps, so anything above that is synthetic.
/// </summary>
public enum SmoothnessMode
{
    /// <summary>Play frames exactly as served.</summary>
    Off,

    /// <summary>mpv display-resample + interpolation (blends frames to the monitor's refresh rate).</summary>
    Smooth,

    /// <summary>True motion interpolation (e.g. 60 to 120fps). Not implemented yet; behaves like Smooth.</summary>
    Motion
}

public sealed class AppSettings
{
    public CodecPreference Codec { get; set; } = CodecPreference.Auto;

    /// <summary>User setting: higher-than-60fps smoothing. Default is Off.</summary>
    public SmoothnessMode Smoothness { get; set; } = SmoothnessMode.Off;

    /// <summary>Optional cap on video height (e.g. 1080). Null means no cap.</summary>
    public int? MaxHeight { get; set; }

    public string? YtDlpPath { get; set; }
    public string? MpvPath { get; set; }
}
