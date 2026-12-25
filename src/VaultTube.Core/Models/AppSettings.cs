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

/// <summary>Where Play shows the video.</summary>
public enum PlayerMode
{
    /// <summary>Inside the VaultTube window (libmpv). Falls back to the mpv window if libmpv can't start.</summary>
    Embedded,

    /// <summary>In a separate mpv window.</summary>
    ExternalWindow
}

/// <summary>How the separate mpv window looks and behaves.</summary>
public enum MpvWindowStyle
{
    /// <summary>mpv exactly as it ships.</summary>
    Plain,

    /// <summary>mpv with a few VaultTube touches: the video title on screen, larger on-screen text, a bigger cache and a sensible window size.</summary>
    VaultTube
}

public sealed class AppSettings
{
    /// <summary>Embedded player or the mpv window. Embedded is the default.</summary>
    public PlayerMode PlayerMode { get; set; } = PlayerMode.Embedded;

    /// <summary>Look of the separate mpv window (also used by "Pop out").</summary>
    public MpvWindowStyle PopOutStyle { get; set; } = MpvWindowStyle.VaultTube;

    /// <summary>
    /// mpv's hardware decoding mode for the embedded player. "auto-copy" works with any graphics setup;
    /// try "auto-safe" for zero-copy decoding, or "no" for software decoding.
    /// </summary>
    public string EmbeddedHwdec { get; set; } = "auto-copy";

    /// <summary>
    /// Whether mpv flips the picture vertically when drawing into the window. True is right for most setups; set it to
    /// false in settings.json if the embedded picture appears upside down.
    /// </summary>
    public bool EmbeddedFlipY { get; set; } = true;

    /// <summary>Volume of the embedded player (0 to 130), remembered between runs.</summary>
    public int EmbeddedVolume { get; set; } = 100;

    public CodecPreference Codec { get; set; } = CodecPreference.Auto;

    /// <summary>User setting: higher-than-60fps smoothing. Default is Off.</summary>
    public SmoothnessMode Smoothness { get; set; } = SmoothnessMode.Off;

    /// <summary>Optional cap on video height (e.g. 1080). Null means no cap.</summary>
    public int? MaxHeight { get; set; }

    /// <summary>
    /// Preferred audio language code (such as "en"). Null plays the track the uploader published, which is
    /// what you want unless a video offers auto-dubbed tracks and you'd rather hear another language.
    /// </summary>
    public string? AudioLanguage { get; set; }

    public string? YtDlpPath { get; set; }
    public string? MpvPath { get; set; }

    /// <summary>Last chosen download preset.</summary>
    public DownloadPreset DownloadPreset { get; set; } = DownloadPreset.Best;

    /// <summary>Where downloads go. Null means ~/Videos/VaultTube.</summary>
    public string? DownloadFolder { get; set; }

    /// <summary>Embed the thumbnail as cover art in downloaded files (needs ffmpeg). Off by default.</summary>
    public bool EmbedThumbnail { get; set; }

    /// <summary>Skip sponsor segments, self-promotion and interaction reminders using the community SponsorBlock database. Off by default (it asks sponsor.ajay.app about each video).</summary>
    public bool SponsorBlock { get; set; }

    /// <summary>Look for a newer VaultTube in the GitHub releases when the app starts.</summary>
    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>Install an update on its own as soon as the start-up check finds one (Linux packages still ask for your password).</summary>
    public bool AutoInstallUpdates { get; set; }

    /// <summary>"stable" (tagged production releases) or "dev" (a build of every commit).</summary>
    public string UpdateChannel { get; set; } = "stable";

    /// <summary>GitHub repository (owner/name) whose releases are checked for updates.</summary>
    public string UpdateRepository { get; set; } = "or8it-dev/VaultTube";

    /// <summary>Id of the colour theme (see ThemeCatalog). Unknown ids fall back to VaultTube Dark.</summary>
    public string Theme { get; set; } = "vaulttube-dark";

    /// <summary>Remove YouTube Shorts from search results and the subscriptions feed. Off by default.</summary>
    public bool HideShorts { get; set; }

    /// <summary>Which SponsorBlock categories are skipped (sponsor, selfpromo, interaction, intro, outro, preview, filler).</summary>
    public List<string> SponsorCategories { get; set; } = ["sponsor", "selfpromo", "interaction"];

    /// <summary>yt-dlp filename template for downloads, such as "%(title)s [%(id)s]". Empty uses the default.</summary>
    public string? FilenameTemplate { get; set; }

    /// <summary>When the Feed tab was last looked at; videos published after this count as new in the tab's badge.</summary>
    public DateTimeOffset? FeedSeenUtc { get; set; }

    /// <summary>Show a desktop notification when a subscribed channel uploads (Linux, via notify-send).</summary>
    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>How often subscribed channels are checked, in minutes (5 to 720).</summary>
    public int FeedPollMinutes { get; set; } = 30;
}
