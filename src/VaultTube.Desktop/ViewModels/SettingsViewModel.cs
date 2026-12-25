using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Services;
using VaultTube.Desktop.Services;

namespace VaultTube.Desktop.ViewModels;

public sealed record HeightOption(string Label, int? Height);

public sealed record PollOption(string Label, int Minutes);

public sealed record PlayerModeOption(PlayerMode Mode, string Label);

/// <summary>A choice for how the embedded player decodes video. <see cref="Value"/> is the mpv hwdec value.</summary>
public sealed record DecoderOption(string Value, string Label);

public sealed record PopOutStyleOption(MpvWindowStyle Style, string Label);

/// <summary>
/// The Settings tab. Codec, smoothness, the download preset and notifications live on the other view models
/// (so the video page and this tab always agree); this one covers the rest of settings.json.
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly ShellContext _ctx;

    public IReadOnlyList<HeightOption> HeightOptions { get; } =
    [
        new("No limit (up to 4K)", null),
        new("1440p", 1440),
        new("1080p", 1080),
        new("720p", 720),
        new("480p", 480)
    ];

    public IReadOnlyList<PollOption> PollOptions { get; } =
    [
        new("Every 15 minutes", 15),
        new("Every 30 minutes", 30),
        new("Every hour", 60),
        new("Every 2 hours", 120),
        new("Every 6 hours", 360)
    ];

    public IReadOnlyList<PlayerModeOption> PlayerModeOptions { get; } =
    [
        new(PlayerMode.Embedded, "In the VaultTube window"),
        new(PlayerMode.ExternalWindow, "In a separate mpv window")
    ];

    public IReadOnlyList<DecoderOption> DecoderOptions { get; } =
    [
        new("auto-copy", "Automatic (recommended)"),
        new("auto", "Automatic, zero-copy"),
        new("nvdec-copy", "NVIDIA (NVDEC)"),
        new("vaapi-copy", "Intel / AMD (VAAPI)"),
        new("no", "Software (CPU)")
    ];

    public IReadOnlyList<PopOutStyleOption> PopOutStyleOptions { get; } =
    [
        new(MpvWindowStyle.VaultTube, "VaultTube style"),
        new(MpvWindowStyle.Plain, "Plain mpv")
    ];

    /// <summary>Every colour theme, for the picker under Settings > Appearance.</summary>
    public IReadOnlyList<ThemeOption> ThemeOptions { get; } = ThemeCatalog.All.Select(t => new ThemeOption(t)).ToList();

    [ObservableProperty] private ThemeOption _selectedTheme;

    [ObservableProperty] private PlayerModeOption _selectedPlayerMode;
    [ObservableProperty] private DecoderOption _selectedDecoder;
    [ObservableProperty] private PopOutStyleOption _selectedPopOutStyle;

    public IReadOnlyList<AudioLanguageOption> AudioLanguageOptions { get; }

    [ObservableProperty] private AudioLanguageOption _selectedAudioLanguage;
    [ObservableProperty] private HeightOption _selectedHeight;
    [ObservableProperty] private PollOption _selectedPoll;
    [ObservableProperty] private bool _embedThumbnail;
    [ObservableProperty] private bool _sponsorBlock;
    [ObservableProperty] private bool _hideShorts;
    [ObservableProperty] private string _filenameTemplate = "";

    public IReadOnlyList<SponsorCategoryOption> SponsorCategoryOptions { get; }

    [ObservableProperty] private string _downloadFolder;
    [ObservableProperty] private string _ytDlpPath;
    [ObservableProperty] private string _mpvPath;
    [ObservableProperty] private string _message = "";

    /// <summary>Raised when the quality cap changes, so the video page can rebuild its quality list.</summary>
    public event Action? QualityLimitChanged;

    /// <summary>Raised when the default audio language changes, so the video page can re-pick the audio track.</summary>
    public event Action? AudioLanguageChanged;

    public string SettingsFile => _ctx.SettingsService.FilePath;

    public SettingsViewModel(ShellContext ctx)
    {
        _ctx = ctx;
        var s = ctx.Settings;

        var theme = ThemeCatalog.Find(s.Theme);
        _selectedTheme = ThemeOptions.First(o => o.Id == theme.Id);
        _selectedPlayerMode = PlayerModeOptions.FirstOrDefault(o => o.Mode == s.PlayerMode) ?? PlayerModeOptions[0];
        _selectedDecoder = DecoderOptions.FirstOrDefault(o => o.Value == s.EmbeddedHwdec) ?? DecoderOptions[0];
        _selectedPopOutStyle = PopOutStyleOptions.FirstOrDefault(o => o.Style == s.PopOutStyle) ?? PopOutStyleOptions[0];

        // A language typed into settings.json that isn't in the list is added, so it shows and isn't lost.
        var languages = AudioLanguageOption.Common.ToList();
        var saved = AudioLanguageOption.PrimaryCode(s.AudioLanguage);
        if (saved is not null && languages.All(l => l.Code != saved))
            languages.Add(new AudioLanguageOption(saved, AudioLanguageOption.NameFor(saved)));
        AudioLanguageOptions = languages;
        _selectedAudioLanguage = languages.FirstOrDefault(l => l.Code == saved) ?? AudioLanguageOption.Original;

        _selectedHeight = HeightOptions.FirstOrDefault(h => h.Height == s.MaxHeight) ?? HeightOptions[0];
        _selectedPoll = PollOptions.OrderBy(p => Math.Abs(p.Minutes - s.FeedPollMinutes)).First();
        _embedThumbnail = s.EmbedThumbnail;
        _sponsorBlock = s.SponsorBlock;
        _hideShorts = s.HideShorts;
        _filenameTemplate = s.FilenameTemplate ?? "";

        var chosen = SponsorBlockService.CleanCategories(s.SponsorCategories);
        SponsorCategoryOptions = SponsorBlockService.AllCategories
            .Select(id => new SponsorCategoryOption(id, chosen.Contains(id), SaveSponsorCategories))
            .ToList();
        _downloadFolder = s.DownloadFolder ?? "";
        _ytDlpPath = s.YtDlpPath ?? "";
        _mpvPath = s.MpvPath ?? "";
    }

    partial void OnSelectedThemeChanged(ThemeOption value)
    {
        if (value is null) return;
        ThemeService.Apply(value.Theme);
        _ctx.Settings.Theme = value.Id;
        _ctx.SaveSettings();
    }

    partial void OnSelectedHeightChanged(HeightOption value)
    {
        if (value is null) return;
        _ctx.Settings.MaxHeight = value.Height;
        _ctx.SaveSettings();
        QualityLimitChanged?.Invoke();
    }

    partial void OnSelectedPlayerModeChanged(PlayerModeOption value)
    {
        if (value is null) return;
        _ctx.Settings.PlayerMode = value.Mode;
        _ctx.SaveSettings();
    }

    partial void OnSelectedDecoderChanged(DecoderOption value)
    {
        if (value is null) return;
        _ctx.Settings.EmbeddedHwdec = value.Value;
        _ctx.SaveSettings();
    }

    partial void OnSelectedPopOutStyleChanged(PopOutStyleOption value)
    {
        if (value is null) return;
        _ctx.Settings.PopOutStyle = value.Style;
        _ctx.SaveSettings();
    }

    partial void OnSelectedAudioLanguageChanged(AudioLanguageOption value)
    {
        if (value is null) return;
        _ctx.Settings.AudioLanguage = value.Code;
        _ctx.SaveSettings();
        AudioLanguageChanged?.Invoke();
    }

    partial void OnSelectedPollChanged(PollOption value)
    {
        if (value is null) return;
        _ctx.Settings.FeedPollMinutes = value.Minutes;
        _ctx.SaveSettings();
    }

    private void SaveSponsorCategories()
    {
        var picked = SponsorCategoryOptions.Where(o => o.IsChecked).Select(o => o.Id).ToList();
        _ctx.Settings.SponsorCategories = picked.Count == 0 ? [.. SponsorBlockService.DefaultCategories] : picked;
        _ctx.SaveSettings();
    }

    partial void OnFilenameTemplateChanged(string value)
    {
        _ctx.Settings.FilenameTemplate = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        _ctx.SaveSettings();
    }

    partial void OnHideShortsChanged(bool value)
    {
        _ctx.Settings.HideShorts = value;
        _ctx.SaveSettings();
    }

    partial void OnSponsorBlockChanged(bool value)
    {
        _ctx.Settings.SponsorBlock = value;
        _ctx.SaveSettings();
    }

    partial void OnEmbedThumbnailChanged(bool value)
    {
        _ctx.Settings.EmbedThumbnail = value;
        _ctx.SaveSettings();
    }

    /// <summary>Saves the three text settings. Empty means "use the default".</summary>
    [RelayCommand]
    private void SavePaths()
    {
        var folder = Clean(DownloadFolder);
        if (folder is not null && !Path.IsPathRooted(folder))
        {
            Message = "The downloads folder must be a full path, for example /home/you/Videos/VaultTube.";
            return;
        }

        var ytDlp = Clean(YtDlpPath);
        var mpv = Clean(MpvPath);

        if (ytDlp is not null && !File.Exists(ytDlp))
        {
            Message = "yt-dlp wasn't found at that path.";
            return;
        }

        if (mpv is not null && !File.Exists(mpv))
        {
            Message = "mpv wasn't found at that path.";
            return;
        }

        _ctx.Settings.DownloadFolder = folder;
        _ctx.Settings.YtDlpPath = ytDlp;
        _ctx.Settings.MpvPath = mpv;
        _ctx.SaveSettings();

        Message = "Saved. New downloads use the new folder; tool paths apply the next time you play or search.";
    }

    private static string? Clean(string? text)
    {
        var t = text?.Trim().Trim('"');
        return string.IsNullOrEmpty(t) ? null : t;
    }
}

/// <summary>One SponsorBlock category in Settings: a label and a checkbox that saves when toggled.</summary>
public sealed partial class SponsorCategoryOption : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private readonly Action _changed;

    public SponsorCategoryOption(string id, bool isChecked, Action changed)
    {
        Id = id;
        _isChecked = isChecked;
        _changed = changed;
        Label = id switch
        {
            "sponsor" => "Sponsors",
            "selfpromo" => "Self-promotion",
            "interaction" => "Like / subscribe reminders",
            "intro" => "Intros",
            "outro" => "Outros and end cards",
            "preview" => "Previews and recaps",
            "filler" => "Off-topic filler",
            _ => id
        };
    }

    public string Id { get; }
    public string Label { get; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool _isChecked;

    partial void OnIsCheckedChanged(bool value) => _changed();
}
