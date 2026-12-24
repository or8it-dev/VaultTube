namespace VaultTube.Core.Models;

public enum DownloadPreset
{
    /// <summary>Highest resolution and fps available, saved as .mkv.</summary>
    Best,

    /// <summary>Up to 1080p, saved as .mkv.</summary>
    Up1080,

    /// <summary>Up to 720p, saved as .mkv.</summary>
    Up720,

    /// <summary>H.264 video + AAC audio in an .mp4 (plays almost everywhere), up to 1080p.</summary>
    CompatibleMp4,

    /// <summary>Audio only, kept in its original codec (.opus or .m4a).</summary>
    AudioOnly
}

/// <summary>An entry in the download preset dropdown.</summary>
public sealed record DownloadPresetOption(DownloadPreset Preset, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<DownloadPresetOption> All { get; } =
    [
        new(DownloadPreset.Best, "Best quality (.mkv)"),
        new(DownloadPreset.Up1080, "Up to 1080p (.mkv)"),
        new(DownloadPreset.Up720, "Up to 720p (.mkv)"),
        new(DownloadPreset.CompatibleMp4, "Compatible MP4 (H.264, 1080p)"),
        new(DownloadPreset.AudioOnly, "Audio only")
    ];
}

public sealed record DownloadOptions(
    string OutputDir,
    DownloadPreset Preset = DownloadPreset.Best,
    CodecPreference Codec = CodecPreference.Auto,
    bool EmbedThumbnail = false,
    int? MaxHeight = null,
    string? AudioLanguage = null,
    string? FilenameTemplate = null);
