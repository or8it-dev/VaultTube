using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Services;
using VaultTube.Desktop.Services;

namespace VaultTube.Desktop.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private const int TabDownloads = 3;
    private const int TabSettings = 6;
    private const int TabChannel = 7;

    private readonly SettingsService _settingsService = new();
    private readonly AppSettings _settings;
    private readonly ShellContext _ctx;
    private readonly VideoInfoCache _cache = new();
    private readonly WatchHistory _history = new();

    private MpvPlayerService? _player;
    private VideoInfo? _video;
    private string? _videoUrl;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _videoCts;

    public CodecPreference[] CodecOptions { get; } = Enum.GetValues<CodecPreference>();
    public SmoothnessMode[] SmoothnessOptions { get; } = Enum.GetValues<SmoothnessMode>();

    public ObservableCollection<ResultItemViewModel> Results { get; } = new();
    public ObservableCollection<QualityOption> QualityOptions { get; } = new();

    /// <summary>"Use the setting" entry at the top of the video page's audio language list.</summary>
    private static readonly AudioLanguageOption UseSetting = new(null, "Default (from Settings)");

    /// <summary>Audio languages this video offers. Only shown when there is a real choice.</summary>
    public ObservableCollection<AudioLanguageOption> AudioChoices { get; } = new();

    public DownloadsViewModel Downloads { get; }
    public SubscriptionsViewModel Subscriptions { get; }
    public ChannelPageViewModel Channel { get; }
    public UpdatesViewModel Updates { get; }
    public HistoryViewModel History { get; }
    public PlaylistsViewModel Playlists { get; }
    public PlayerViewModel Player { get; }
    public ToolsViewModel Tools { get; }
    public SettingsViewModel SettingsPage { get; }

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _status = "Search YouTube, or paste a link or video ID.";
    [ObservableProperty] private string _ytDlpVersion = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBusy))] private bool _isSearching;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBusy))] private bool _isLoadingVideo;

    [ObservableProperty] private ResultItemViewModel? _selectedResult;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBrowsing))] private bool _hasVideo;

    /// <summary>Fullscreen is just the window's state; everything below follows from it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFullscreen))]
    private Avalonia.Controls.WindowState _windowState = Avalonia.Controls.WindowState.Normal;

    /// <summary>True while a video plays and the mouse and keyboard have been still for a few seconds.</summary>
    [ObservableProperty] private bool _isIdle;

    private DateTime _lastActivity = DateTime.UtcNow;

    private static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(3);

    public bool IsFullscreen => WindowState == Avalonia.Controls.WindowState.FullScreen;

    // ---------------------------------------------------------------- smooth layout
    //
    // Nothing in the layout jumps. Four numbers glide between their states with easing curves, and every size,
    // margin and opacity below is worked out from them on each frame:
    //   _watch    0 = browsing the big grid, 1 = on the video page
    //   _side     1 = side panel shown, 0 = hidden (idle or fullscreen)
    //   _chrome   1 = window bars and margins, 0 = fullscreen
    //   _controls 1 = pill / rail shown, 0 = hidden while idle

    private readonly Tween _watch = new(0, 0.42, Easing.InOutCubic);
    private readonly Tween _side = new(1, 0.34, Easing.OutCubic);
    private readonly Tween _chrome = new(1, 0.38, Easing.InOutCubic);
    private readonly Tween _controls = new(1, 0.30, Easing.OutCubic);
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private DispatcherTimer? _animTimer;
    private TimeSpan _lastTick;

    /// <summary>Width of the main area, reported by the window; the sliding columns are worked out from it.</summary>
    public double AvailableWidth { get; private set; }

    public void SetAvailableWidth(double width)
    {
        AvailableWidth = width;
        NotifyLayout();
    }

    private static readonly string[] LayoutProperties =
    [
        nameof(WindowMargin), nameof(ChromeOpacity), nameof(TopBarMax), nameof(BottomBarMax), nameof(BackMax), nameof(BackMargin),
        nameof(InfoMax), nameof(InfoMargin), nameof(SidebarWidth), nameof(VideoColumnWidth), nameof(GapWidth),
        nameof(GridOpacity), nameof(GridVisible), nameof(ListOpacity), nameof(ListVisible), nameof(WatchOpacity), nameof(WatchVisible),
        nameof(SidebarOpacity), nameof(SidebarVisible), nameof(PillOpacity), nameof(PillHit), nameof(RailOpacity), nameof(RailHit)
    ];

    private void NotifyLayout()
    {
        foreach (var name in LayoutProperties) OnPropertyChanged(name);
    }

    private void RetargetSide() => _side.MoveTo(!HasVideo || (!IsFullscreen && !IsIdle) ? 1 : 0);

    private void StartAnimating()
    {
        _animTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, OnAnimTick);
        if (_animTimer.IsEnabled) return;
        _lastTick = _clock.Elapsed;
        _animTimer.Start();
    }

    private void OnAnimTick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed;
        var dt = Math.Min(0.1, (now - _lastTick).TotalSeconds);
        _lastTick = now;

        var changed = _watch.Step(dt) | _side.Step(dt) | _chrome.Step(dt) | _controls.Step(dt);
        if (changed) NotifyLayout();
        if (!_watch.IsMoving && !_side.IsMoving && !_chrome.IsMoving && !_controls.IsMoving) _animTimer?.Stop();
    }

    partial void OnHasVideoChanged(bool value)
    {
        _watch.MoveTo(value ? 1 : 0);
        RetargetSide();
        StartAnimating();
    }

    partial void OnWindowStateChanged(Avalonia.Controls.WindowState value)
    {
        _chrome.MoveTo(value == Avalonia.Controls.WindowState.FullScreen ? 0 : 1);
        RetargetSide();
        StartAnimating();
    }

    partial void OnIsIdleChanged(bool value)
    {
        _controls.MoveTo(value ? 0 : 1);
        RetargetSide();
        StartAnimating();
    }

    /// <summary>Called on any mouse or keyboard activity: brings the hidden controls back.</summary>
    public void Poke()
    {
        _lastActivity = DateTime.UtcNow;
        if (IsIdle) IsIdle = false;
    }

    /// <summary>Called a couple of times a second: hides the controls once nothing has moved for a while.</summary>
    public void TickIdle()
    {
        var shouldHide = HasVideo
                         && Player.IsActive
                         && !Player.IsPaused
                         && !Player.IsSeeking
                         && DateTime.UtcNow - _lastActivity > IdleAfter;
        if (IsIdle != shouldHide) IsIdle = shouldHide;
    }

    private static double Ramp(double v, double from, double to) => Easing.Clamp01((v - from) / (to - from));

    // Window bars: they shrink and fade away in fullscreen instead of vanishing.
    public Avalonia.Thickness WindowMargin => new(16 * _chrome.Value);
    public double ChromeOpacity => _chrome.Value;
    public double TopBarMax => 72 * _chrome.Value;
    public double BottomBarMax => 64 * _chrome.Value;
    public double BackMax => 60 * _chrome.Value;
    public Avalonia.Thickness BackMargin => new(0, 0, 0, 10 * _chrome.Value);
    public double InfoMax => 220 * _chrome.Value;
    public Avalonia.Thickness InfoMargin => new(0, 14 * _chrome.Value, 0, 0);

    // Columns: browsing = the lists fill the window; watching = a 340px "up next" panel beside the video.
    // In between, every column is a pixel width that adds up to the window, so the video slides in smoothly.
    private double Panel => 340 * _side.Value;
    private double Gap => 16 * _watch.Value * _side.Value;
    private bool HaveWidth => AvailableWidth > 1;

    public Avalonia.Controls.GridLength SidebarWidth
    {
        get
        {
            var w = _watch.Value;
            if (w <= 0.0001) return new Avalonia.Controls.GridLength(1, Avalonia.Controls.GridUnitType.Star);
            if (w >= 0.9999 || !HaveWidth) return new Avalonia.Controls.GridLength(Panel);
            return new Avalonia.Controls.GridLength(Easing.Lerp(AvailableWidth, Panel, w));
        }
    }

    public Avalonia.Controls.GridLength VideoColumnWidth
    {
        get
        {
            var w = _watch.Value;
            if (w <= 0.0001) return new Avalonia.Controls.GridLength(0);
            if (w >= 0.9999 || !HaveWidth) return new Avalonia.Controls.GridLength(1, Avalonia.Controls.GridUnitType.Star);
            var side = Easing.Lerp(AvailableWidth, Panel, w);
            return new Avalonia.Controls.GridLength(Math.Max(0, AvailableWidth - side - Gap));
        }
    }

    public Avalonia.Controls.GridLength GapWidth => new(_watch.Value <= 0.0001 ? 0 : Gap);

    // Cross-fades: the card grid fades out, then the compact list fades in; the video page fades in over the slide.
    public double GridOpacity => 1 - Ramp(_watch.Value, 0, 0.45);
    public bool GridVisible => _watch.Value < 0.5;
    public double ListOpacity => Ramp(_watch.Value, 0.55, 1);
    public bool ListVisible => _watch.Value >= 0.5;
    public double WatchOpacity => Ramp(_watch.Value, 0.3, 1);
    public bool WatchVisible => _watch.Value > 0.02;

    public double SidebarOpacity => Easing.Lerp(1, _side.Value, _watch.Value);
    public bool SidebarVisible => _watch.Value < 0.9999 || _side.Value > 0.001;

    // The pill (windowed) and rail (fullscreen) cross-fade with fullscreen and with the idle auto-hide.
    public double PillOpacity => _controls.Value * _chrome.Value;
    public bool PillHit => _controls.Value > 0.5 && _chrome.Value > 0.5;
    public double RailOpacity => _controls.Value * (1 - _chrome.Value);
    public bool RailHit => _controls.Value > 0.5 && _chrome.Value < 0.5;

    [RelayCommand]
    public void ToggleFullscreen()
    {
        if (!HasVideo) return;
        WindowState = IsFullscreen ? Avalonia.Controls.WindowState.Normal : Avalonia.Controls.WindowState.FullScreen;
        Poke();
    }

    public void ExitFullscreen()
    {
        if (IsFullscreen) WindowState = Avalonia.Controls.WindowState.Normal;
    }

    public bool IsBrowsing => !HasVideo;

    /// <summary>Leaves the video page and goes back to the big grid.</summary>
    [RelayCommand]
    private void CloseVideo()
    {
        ExitFullscreen();
        Player.Stop();
        SelectedResult = null;
        Subscriptions.SelectedFeedItem = null;
        HasVideo = false;
    }
    [ObservableProperty] private string _videoTitle = "";
    [ObservableProperty] private string _videoMeta = "";
    [ObservableProperty] private string _videoChannel = "";
    [ObservableProperty] private string _videoChannelInitial = "?";
    [ObservableProperty] private Avalonia.Media.IBrush _videoChannelBrush = Avalonia.Media.Brushes.Gray;
    [ObservableProperty] private string _videoDescription = "";
    [ObservableProperty] private string _selectedFormats = "";
    [ObservableProperty] private Bitmap? _videoThumbnail;
    [ObservableProperty] private QualityOption? _selectedQuality;
    [ObservableProperty] private AudioLanguageOption? _selectedAudioChoice;
    [ObservableProperty] private bool _hasAudioChoices;

    [ObservableProperty] private bool _canSubscribe;
    [ObservableProperty] private string _subscribeText = "Subscribe";

    [ObservableProperty] private CodecPreference _codec;
    [ObservableProperty] private SmoothnessMode _smoothness;

    public bool IsBusy => IsSearching || IsLoadingVideo;

    public MainViewModel()
    {
        _settings = _settingsService.Load();
        ThemeService.Apply(ThemeCatalog.Find(_settings.Theme));

        // Assign backing fields directly so loading doesn't trigger a save.
        _codec = _settings.Codec;
        _smoothness = _settings.Smoothness;

        _ctx = new ShellContext
        {
            SettingsService = _settingsService,
            Settings = _settings,
            SetStatus = PostStatus,
            OpenVideo = OpenVideoFromElsewhere
        };

        Downloads = new DownloadsViewModel(_ctx);
        Subscriptions = new SubscriptionsViewModel(_ctx);
        Channel = new ChannelPageViewModel(_ctx, Subscriptions);
        Updates = new UpdatesViewModel(_ctx);
        _ = Updates.AutoCheckAsync();
        Subscriptions.FeedUpdated += () => OnFeedChanged();
        Subscriptions.Changed += UpdateSubscribeState;
        History = new HistoryViewModel(_ctx, _history);
        Playlists = new PlaylistsViewModel(_ctx);
        Player = new PlayerViewModel(_ctx);
        Player.ProgressChanged += OnPlaybackProgress;
        Player.EmbeddedFailed += OnEmbeddedFailed;
        Player.Notice += message => Status = message;
        SettingsPage = new SettingsViewModel(_ctx);
        SettingsPage.QualityLimitChanged += RebuildQualities;
        SettingsPage.AudioLanguageChanged += UpdateSelectionText;

        Tools = new ToolsViewModel(_ctx, () => Player.EmbeddedStatus);
        Tools.ToolsChanged += () => _ = RefreshVersionAsync();

        // First run on a computer without yt-dlp: go straight to where it can be installed.
        if (Tools.YtDlpMissing)
        {
            SelectedTab = TabSettings;
            Status = "yt-dlp isn't installed yet. Press \"Install missing tools\" under Settings > Tools.";
        }

        _ = RefreshVersionAsync();
    }

    /// <summary>Stops mpv, downloads and background checks. Called when the window closes.</summary>
    public void Shutdown()
    {
        _searchCts?.Cancel();
        _videoCts?.Cancel();
        _player?.Stop();
        Player.Dispose();
        _history.Save();
        Downloads.Dispose();
        Subscriptions.Dispose();
    }

    partial void OnCodecChanged(CodecPreference value)
    {
        _settings.Codec = value;
        _settingsService.Save(_settings);
        RebuildQualities();
    }

    partial void OnSmoothnessChanged(SmoothnessMode value)
    {
        _settings.Smoothness = value;
        _settingsService.Save(_settings);
    }

    partial void OnSelectedQualityChanged(QualityOption? value) => UpdateSelectionText();

    partial void OnSelectedAudioChoiceChanged(AudioLanguageOption? value) => UpdateSelectionText();

    /// <summary>The language to play: this video's own choice, or the default from Settings.</summary>
    private string? WantedAudioLanguage =>
        SelectedAudioChoice is null || ReferenceEquals(SelectedAudioChoice, UseSetting)
            ? _settings.AudioLanguage
            : SelectedAudioChoice.Code;

    private void RebuildAudioChoices()
    {
        AudioChoices.Clear();

        var languages = _video is null ? [] : FormatSelector.ListAudioLanguages(_video.Formats);
        if (languages.Count > 1)
        {
            AudioChoices.Add(UseSetting);
            AudioChoices.Add(AudioLanguageOption.Original);
            foreach (var language in languages) AudioChoices.Add(language);
        }

        HasAudioChoices = AudioChoices.Count > 0;
        SelectedAudioChoice = AudioChoices.Count > 0 ? AudioChoices[0] : null;
    }

    partial void OnSelectedResultChanged(ResultItemViewModel? value)
    {
        if (value is not null)
            _ = LoadVideoAsync(value.Result.Url);
    }

    // ---------------------------------------------------------------- search

    /// <summary>Opens a channel's profile page (from a card, a row or the video page).</summary>
    public void OpenChannel(string? channelId, string? name)
    {
        if (!YouTubeIds.IsChannelId(channelId))
        {
            Status = "That channel can't be opened from here (YouTube didn't say which channel it is).";
            return;
        }

        SelectedTab = TabChannel;
        _ = Channel.OpenAsync(channelId!, name);
    }

    [RelayCommand]
    private void OpenVideoChannel() => OpenChannel(_video?.ChannelId, VideoChannel);

    private string? _lastQuery;
    private int _searchCount = 20;

    /// <summary>True once a search has run and yt-dlp could still be asked for more (up to 100).</summary>
    public bool CanLoadMore => _lastQuery is not null && Results.Count > 0 && _searchCount < 100 && !IsSearching;

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_lastQuery is null || _searchCount >= 100) return;
        var ytDlp = _ctx.GetYtDlp();
        if (ytDlp is null) return;

        var count = Math.Min(100, _searchCount + 20);
        IsSearching = true;
        Status = "Loading more...";
        try
        {
            var found = await ytDlp.SearchAsync(_lastQuery, count);
            if (_ctx.Settings.HideShorts) found = ShortsFilter.Remove(found);

            var known = Results.Select(r => r.Result.Id).ToHashSet();
            var added = 0;
            foreach (var result in found.Where(r => known.Add(r.Id)))
            {
                var item = new ResultItemViewModel(result);
                Results.Add(item);
                _ = item.LoadThumbnailAsync();
                added++;
            }

            _searchCount = count;
            Status = added == 0 ? "No more results." : $"{Results.Count} results.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsSearching = false;
            OnPropertyChanged(nameof(CanLoadMore));
        }
    }

    // ---- "N new" badge on the Feed tab
    private const int TabFeed = 1;

    public string FeedHeader
    {
        get
        {
            var seen = _settings.FeedSeenUtc;
            var fresh = seen is null ? 0 : Subscriptions.Feed.Count(i => i.Result.PublishedUtc > seen);
            return fresh > 0 ? $"Feed  ·  {fresh} new" : "Feed";
        }
    }

    private void MarkFeedSeen()
    {
        _settings.FeedSeenUtc = DateTimeOffset.UtcNow;
        _ctx.SaveSettings();
        OnPropertyChanged(nameof(FeedHeader));
    }

    partial void OnSelectedTabChanged(int value)
    {
        if (value == TabFeed) MarkFeedSeen();
    }

    private void OnFeedChanged()
    {
        // The first run only starts the clock, so an old feed doesn't show up as "new".
        if (_settings.FeedSeenUtc is null || SelectedTab == TabFeed) MarkFeedSeen();
        else OnPropertyChanged(nameof(FeedHeader));
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        var text = SearchText?.Trim() ?? "";
        if (text.Length == 0) return;

        if (_ctx.Settings.HideShorts && ShortsFilter.IsShortsUrl(text))
        {
            Status = "Shorts are turned off (Settings > Playback > Hide Shorts).";
            return;
        }

        if (YtDlpService.LooksLikeUrlOrId(text))
        {
            SelectedResult = null;
            await LoadVideoAsync(text);
            return;
        }

        var ytDlp = _ctx.GetYtDlp();
        if (ytDlp is null) return;

        SelectedTab = 0;

        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();

        IsSearching = true;
        Status = $"Searching for \"{text}\"...";
        try
        {
            var found = await ytDlp.SearchAsync(text, _ctx.Settings.HideShorts ? 30 : 20, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (_ctx.Settings.HideShorts) found = ShortsFilter.Remove(found).Take(20).ToList();

            SelectedResult = null;
            Results.Clear();
            _lastQuery = text;
            _searchCount = 20;
            foreach (var result in found)
            {
                var item = new ResultItemViewModel(result);
                Results.Add(item);
                _ = item.LoadThumbnailAsync();
            }

            Status = found.Count == 0 ? "No results." : $"{found.Count} results.";
            OnPropertyChanged(nameof(CanLoadMore));
        }
        catch (OperationCanceledException)
        {
            // A newer search replaced this one.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested) Status = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts)) IsSearching = false;
            OnPropertyChanged(nameof(CanLoadMore));
        }
    }

    // ---------------------------------------------------------------- video page

    private void OpenVideoFromElsewhere(string url) => _ = LoadVideoAsync(url);

    private async Task LoadVideoAsync(string urlOrId)
    {
        var ytDlp = _ctx.GetYtDlp();
        if (ytDlp is null) return;

        string url;
        try
        {
            url = YtDlpService.NormalizeUrl(urlOrId);
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
            return;
        }

        _videoCts?.Cancel();
        var cts = _videoCts = new CancellationTokenSource();

        IsLoadingVideo = true;
        Status = "Loading video...";
        try
        {
            var info = await ResolveAsync(ytDlp, url, cts.Token);
            if (cts.IsCancellationRequested) return;

            ShowVideo(url, info);
            Status = "Ready. Press Play.";
            _ = LoadVideoThumbnailAsync(info);
        }
        catch (OperationCanceledException)
        {
            // Another video was selected.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
            {
                _video = null;
                _videoUrl = null;
                HasVideo = false;
                Status = ex.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_videoCts, cts)) IsLoadingVideo = false;
        }
    }

    private async Task<VideoInfo> ResolveAsync(YtDlpService ytDlp, string url, CancellationToken ct)
    {
        if (_cache.TryGet(url, out var cached))
            return cached;

        var info = await ytDlp.GetVideoInfoAsync(url, ct);
        _cache.Set(url, info);
        return info;
    }

    private void ShowVideo(string url, VideoInfo info)
    {
        _video = info;
        _videoUrl = url;

        VideoTitle = info.Title;
        VideoMeta = DisplayFormat.Join(DisplayFormat.Duration(info.DurationSeconds));
        VideoChannel = info.Channel ?? "";
        VideoChannelInitial = VideoChannel.Trim().Length > 0 ? VideoChannel.Trim()[..1].ToUpperInvariant() : "?";
        VideoChannelBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(AvatarPalette.For(info.Channel)));
        VideoDescription = info.Description ?? "";
        VideoThumbnail = null;
        HasVideo = true;

        RebuildAudioChoices();
        RebuildQualities();
        UpdateSubscribeState();
    }

    private async Task LoadVideoThumbnailAsync(VideoInfo info)
    {
        var url = YouTubeIds.IsVideoId(info.Id)
            ? $"https://i.ytimg.com/vi/{info.Id}/hqdefault.jpg"
            : info.ThumbnailUrl;

        var bitmap = await ThumbnailLoader.LoadAsync(url);
        if (ReferenceEquals(_video, info))
            VideoThumbnail = bitmap;
    }

    // ---------------------------------------------------------------- subscribe and download

    private void UpdateSubscribeState()
    {
        var channelId = _video?.ChannelId;
        CanSubscribe = YouTubeIds.IsChannelId(channelId);
        SubscribeText = CanSubscribe && Subscriptions.IsSubscribed(channelId!) ? "Unsubscribe" : "Subscribe";
    }

    [RelayCommand]
    private void ToggleSubscribe()
    {
        var video = _video;
        if (video is null || !YouTubeIds.IsChannelId(video.ChannelId))
        {
            Status = "This video doesn't report a channel, so it can't be subscribed to.";
            return;
        }

        var channelId = video.ChannelId!;
        Subscriptions.Toggle(channelId, video.Channel ?? channelId);
        UpdateSubscribeState();
        Channel.RefreshSubscribeState();
    }

    [RelayCommand]
    private void AddToPlaylist()
    {
        if (_video is null) { Status = "Pick a video first."; return; }
        Status = Playlists.AddToChosen(_video);
    }

    [RelayCommand]
    private void WatchLater()
    {
        if (_video is null) { Status = "Pick a video first."; return; }
        Status = Playlists.AddToWatchLater(_video);
    }

    [RelayCommand]
    private void Download()
    {
        if (_video is null || _videoUrl is null)
        {
            Status = "Pick a video first.";
            return;
        }

        if (Downloads.Enqueue(_videoUrl, _video.Title))
            SelectedTab = TabDownloads;
    }

    // ---------------------------------------------------------------- quality

    private void RebuildQualities()
    {
        // Remember the resolution + fps the user had picked so it carries over to the next video.
        var previous = SelectedQuality?.Format;

        QualityOptions.Clear();
        QualityOptions.Add(QualityOption.Auto);

        if (_video is not null)
        {
            foreach (var format in FormatSelector.ListVideoOptions(_video.Formats, Codec, _settings.MaxHeight))
                QualityOptions.Add(new QualityOption(format.Label, format));
        }

        SelectedQuality = previous is null
            ? QualityOptions[0]
            : QualityOptions.FirstOrDefault(q => q.Format is { } f &&
                                                 f.Height == previous.Height &&
                                                 Math.Round(f.Fps ?? 0) == Math.Round(previous.Fps ?? 0))
              ?? QualityOptions[0];

        UpdateSelectionText();
    }

    private StreamFormat? PickVideoFormat(VideoInfo info)
    {
        if (SelectedQuality?.Format is { } chosen)
        {
            // Match by ID so a freshly re-resolved video (new stream URLs) still honours the choice.
            var match = info.Formats.FirstOrDefault(f => f.FormatId == chosen.FormatId);
            if (match is not null) return match;
        }

        return FormatSelector.PickVideo(info.Formats, Codec, _settings.MaxHeight);
    }

    private void UpdateSelectionText()
    {
        if (_video is null)
        {
            SelectedFormats = "";
            return;
        }

        var video = PickVideoFormat(_video);
        if (video is null)
        {
            var combined = FormatSelector.PickCombined(_video.Formats, _settings.MaxHeight);
            SelectedFormats = combined is null ? "No playable streams found." : $"Stream: {combined.Label}";
            return;
        }

        var audio = FormatSelector.PickAudio(_video.Formats, video, language: WantedAudioLanguage);
        SelectedFormats = $"Video: {video.Label}   |   Audio: {audio?.Label ?? "none"}";
    }

    // ---------------------------------------------------------------- playback

    /// <summary>Everything needed to start (or restart) a video, resolved once so pop-out can reuse it.</summary>
    private sealed record PlayContext(
        VideoInfo Info,
        StreamFormat? Video,
        StreamFormat? Audio,
        PlaybackRequest Request,
        YtdlFallbackRequest Fallback);

    private PlayContext? _lastPlay;
    private int _playToken;
    private int _historySaveCounter;
    private bool _embeddedGaveUp;

    /// <summary>Resolves the open video and picks its streams. Shows a message and returns null on failure.</summary>
    private async Task<PlayContext?> PrepareAsync()
    {
        if (_video is null || _videoUrl is null)
        {
            Status = "Pick a video first.";
            return null;
        }

        var ytDlp = _ctx.GetYtDlp();
        if (ytDlp is null) return null;

        VideoInfo info;
        try
        {
            // Stream URLs expire, so this re-resolves the video if the cached copy is too old.
            Status = "Preparing stream...";
            info = await ResolveAsync(ytDlp, _videoUrl, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            return null;
        }

        var video = PickVideoFormat(info);
        var audio = FormatSelector.PickAudio(info.Formats, video, language: WantedAudioLanguage);
        var combined = video is null ? FormatSelector.PickCombined(info.Formats, _settings.MaxHeight) : null;

        var request = PlaybackPlanner.BuildRequest(info, video, audio, combined);
        if (request is null)
        {
            Status = "No playable streams were found for this video.";
            return null;
        }

        var fallback = PlaybackPlanner.BuildFallback(
            info, video, audio, _settings.MaxHeight, ToolLocator.Find("yt-dlp", _settings.YtDlpPath));

        return new PlayContext(info, video, audio, request, fallback);
    }

    /// <summary>Notes the video in the history and returns where to resume (or null to start over).</summary>
    private double? BeginHistory(VideoInfo info)
    {
        var resumeAt = _history.GetResumePosition(info.Id);
        _history.Record(info.Id, info.Title, info.Channel, info.DurationSeconds, DateTimeOffset.UtcNow);
        _history.Save();
        Dispatcher.UIThread.Post(History.Refresh);
        return resumeAt;
    }

    private void OnPlaybackProgress(MpvProgress progress)
    {
        var id = _lastPlay?.Info.Id;
        if (id is null) return;

        _history.UpdatePosition(id, progress.PositionSeconds, progress.DurationSeconds);
        if (Interlocked.Increment(ref _historySaveCounter) % 5 == 0) _history.Save(); // about every 10 seconds
    }

    /// <summary>The player to use for Play: embedded when it is chosen and working, otherwise the mpv window.</summary>
    private bool ShouldEmbed()
    {
        if (_settings.PlayerMode != PlayerMode.Embedded) return false;
        if (_embeddedGaveUp) return false;

        if (!Player.CanEmbed)
        {
            _embeddedGaveUp = true;
            Status = "The embedded player isn't available (" + (Player.UnavailableReason ?? "OpenGL drawing failed") +
                     "). Using the mpv window instead. Details: " + PlayerLog.FilePath;
        }

        return Player.CanEmbed;
    }

    [RelayCommand]
    private async Task PlayAsync()
    {
        var embed = ShouldEmbed();

        var play = await PrepareAsync();
        if (play is null) return;

        var resumeAt = BeginHistory(play.Info);
        var token = ++_playToken;
        _lastPlay = play;

        if (embed)
            await RunEmbeddedAsync(play, resumeAt, token);
        else
            await RunExternalAsync(play, resumeAt, token, popped: false);
    }

    /// <summary>Plays inside the VaultTube window.</summary>
    private async Task RunEmbeddedAsync(PlayContext play, double? resumeAt, int token)
    {
        Status = resumeAt is { } at
            ? $"Playing, resuming at {DisplayFormat.Duration(at)}..."
            : "Playing...";

        Player.SetSkipSegments([]);
        Player.SetChapters(play.Info.Chapters);
        _ = LoadSponsorSegmentsAsync(play.Info.Id, token);

        try
        {
            var load = MpvOptionTranslator.ForStreams(play.Request with { StartSeconds = resumeAt });
            var result = await Player.PlayAsync(load, play.Info.DurationSeconds);
            if (token != _playToken) return; // replaced by another video, or popped out

            if (result.Outcome == PlaybackOutcome.LoadFailed)
            {
                // Typically HTTP 403: YouTube rejected the direct stream. mpv's own yt-dlp hook handles
                // per-stream headers itself, so let it resolve the page instead.
                Status = "YouTube rejected the direct stream. Retrying through yt-dlp...";
                var fallback = MpvOptionTranslator.ForFallback(
                    play.Fallback with { StartSeconds = _history.GetResumePosition(play.Info.Id) ?? resumeAt });
                result = await Player.PlayAsync(fallback, play.Info.DurationSeconds);
                if (token != _playToken) return;
            }

            _history.Save();
            Status = result.Outcome switch
            {
                PlaybackOutcome.Finished => "Playback finished.",
                PlaybackOutcome.Stopped => "Playback stopped.",
                PlaybackOutcome.LoadFailed => "Couldn't open this video. Try another quality, or press Update yt-dlp.",
                _ => "Playback failed."
            };
        }
        catch (OperationCanceledException)
        {
            _history.Save();
        }
        catch (Exception ex)
        {
            _history.Save();
            if (token == _playToken) Status = "Playback failed: " + ex.Message;
        }
    }

    private static readonly HttpClient SponsorHttp = CreateSponsorHttp();

    private static HttpClient CreateSponsorHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VaultTube/1.0 (personal client)");
        return http;
    }

    /// <summary>Fetches the skippable segments (only when the setting is on); any failure just means no skipping.</summary>
    private async Task LoadSponsorSegmentsAsync(string videoId, int token)
    {
        if (!_ctx.Settings.SponsorBlock) return;

        try
        {
            var segments = await new SponsorBlockService(SponsorHttp).GetSegmentsAsync(videoId, SponsorBlockService.CleanCategories(_ctx.Settings.SponsorCategories));
            if (token == _playToken) Player.SetSkipSegments(segments);
        }
        catch
        {
            // Offline or the service is down: play normally.
        }
    }

    /// <summary>Plays in a separate mpv window (the "Play in mpv window" mode, and Pop out).</summary>
    private async Task RunExternalAsync(PlayContext play, double? startAt, int token, bool popped)
    {
        var mpvPath = ToolLocator.Find("mpv", _settings.MpvPath);
        if (mpvPath is null)
        {
            Status = "mpv was not found. Install mpv or set MpvPath in " + _settingsService.FilePath;
            return;
        }

        var style = _settings.PopOutStyle;
        var request = startAt is { } start ? play.Request with { StartSeconds = start } : play.Request;

        _player ??= new MpvPlayerService(mpvPath);
        Status = (popped ? "Popped out to the mpv window" : "Playing in mpv") +
                 (startAt is { } at ? $", resuming at {DisplayFormat.Duration(at)}..." : "...");
        try
        {
            var result = await _player.PlayAsync(request, Smoothness, onProgress: OnPlaybackProgress, style: style);
            if (token != _playToken) return;

            if (result.Outcome == PlaybackOutcome.LoadFailed)
            {
                Status = "YouTube rejected the direct stream. Retrying through yt-dlp...";
                result = await _player.PlayFallbackAsync(
                    play.Fallback with { StartSeconds = _history.GetResumePosition(play.Info.Id) ?? startAt },
                    Smoothness, onProgress: OnPlaybackProgress, style: style);
                if (token != _playToken) return;
            }

            _history.Save();

            Status = result.Outcome switch
            {
                PlaybackOutcome.Finished => "Playback finished.",
                PlaybackOutcome.Stopped => "Playback stopped.",
                PlaybackOutcome.LoadFailed => "mpv couldn't open this video. Try another quality, or press Update yt-dlp.",
                _ => $"mpv exited with an error (code {result.ExitCode})."
            };
        }
        catch (OperationCanceledException)
        {
            _history.Save();
            Status = "Playback stopped.";
        }
        catch (Exception ex)
        {
            _history.Save();
            Status = "Playback failed: " + ex.Message;
        }
    }

    /// <summary>Moves what is playing into a normal mpv window, at the same spot. Also starts a video there directly.</summary>
    [RelayCommand]
    private async Task PopOutAsync()
    {
        var wasEmbedded = Player.IsActive;
        var position = wasEmbedded ? Player.CurrentPositionSeconds : 0;

        PlayContext? play;
        if (wasEmbedded && _lastPlay is { } current && current.Info.Id == _video?.Id)
        {
            play = current; // the streams are still valid, no need to resolve again
        }
        else
        {
            play = await PrepareAsync();
            if (play is null) return;
        }

        // Stop the embedded copy first, and make its leftover completion silent.
        var token = ++_playToken;
        Player.Stop();

        // From the embedded player, carry on from the same spot; otherwise use the saved resume position.
        double? startAt = wasEmbedded ? (position > 2 ? position : null) : BeginHistory(play.Info);
        _lastPlay = play;

        await RunExternalAsync(play, startAt, token, popped: wasEmbedded);
    }

    private void OnEmbeddedFailed(string reason)
    {
        _embeddedGaveUp = true;
        Status = "The embedded player couldn't start OpenGL drawing (" + reason + "). Switching to the mpv window. Details: " + PlayerLog.FilePath;

        // If a video was playing in it, carry on in the mpv window from the same place.
        if (_lastPlay is not null && Player.IsActive)
            PopOutCommand.Execute(null);
    }

    [RelayCommand]
    private void Stop()
    {
        Player.Stop();
        _player?.Stop();
        Status = "Playback stopped.";
    }

    // ---------------------------------------------------------------- yt-dlp upkeep

    [RelayCommand]
    private async Task UpdateYtDlpAsync()
    {
        var ytDlp = _ctx.GetYtDlp();
        if (ytDlp is null) return;

        Status = "Updating yt-dlp...";
        try
        {
            Status = await ytDlp.UpdateAsync();
            _cache.Clear();
            await RefreshVersionAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    private async Task RefreshVersionAsync()
    {
        var path = ToolLocator.Find("yt-dlp", _settings.YtDlpPath);
        if (path is null)
        {
            YtDlpVersion = "yt-dlp not found";
            return;
        }

        try
        {
            YtDlpVersion = "yt-dlp " + await new YtDlpService(path).GetVersionAsync();
        }
        catch (Exception)
        {
            YtDlpVersion = "yt-dlp (version unknown)";
        }
    }

    /// <summary>Sets the status bar text from any thread.</summary>
    private void PostStatus(string text)
    {
        if (Dispatcher.UIThread.CheckAccess())
            Status = text;
        else
            Dispatcher.UIThread.Post(() => Status = text);
    }
}
