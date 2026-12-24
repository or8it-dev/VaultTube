using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Mpv;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>
/// The embedded player and its controls (pause, seek, volume, speed). Owns the libmpv player; the main view
/// model decides what to play and hands it over.
/// </summary>
public partial class PlayerViewModel : ObservableObject, IDisposable
{
    private readonly ShellContext _ctx;
    private readonly Stopwatch _seekClock = Stopwatch.StartNew();
    private DateTime _lastProgress = DateTime.MinValue;
    private bool _updatingFromPlayer;
    private bool _seeking;
    private int _runId;

    /// <summary>The libmpv player, or null when libmpv couldn't start (see <see cref="UnavailableReason"/>).</summary>
    public MpvEngine? Engine { get; }

    public string? UnavailableReason { get; }

    /// <summary>One line for Settings > Tools: whether the embedded player works, and if not, why.</summary>
    public string EmbeddedStatus { get; private set; } = "starting";

    /// <summary>True once OpenGL drawing failed; the embedded player is then skipped for the rest of the session.</summary>
    public bool RenderFailed { get; private set; }

    public bool CanEmbed => Engine is not null && !RenderFailed;

    public bool FlipY => _ctx.Settings.EmbeddedFlipY;

    public IReadOnlyList<double> SpeedOptions { get; } = [0.5, 0.75, 1, 1.25, 1.5, 2];

    /// <summary>Raised (on the UI thread) with a reason when OpenGL drawing couldn't be set up.</summary>
    public event Action<string>? EmbeddedFailed;

    /// <summary>Raised on mpv's thread about every two seconds while playing.</summary>
    public event Action<MpvProgress>? ProgressChanged;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ActiveOpacity))] private bool _isActive;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ThumbCoverOpacity))] private bool _showVideo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PauseText), nameof(PlayPauseGlyph), nameof(PausedOpacity))] private bool _isPaused;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BufferingOpacity))] private bool _isBuffering;
    [ObservableProperty] private string _timeText = "0:00 / 0:00";
    [ObservableProperty] private double _seekValue;
    [ObservableProperty] private double _seekMax = 1;
    [ObservableProperty] private double _volume;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SpeedText))] private double _selectedSpeed = 1;

    // Overlays fade in and out (the XAML gives them an opacity transition) instead of popping.
    public double ActiveOpacity => IsActive ? 1 : 0;
    public double ThumbCoverOpacity => ShowVideo ? 0 : 1;
    public double BufferingOpacity => IsBuffering ? 1 : 0;
    public double PausedOpacity => IsPaused ? 0.8 : 0;
    public double StatsOpacity => ShowStats ? 1 : 0;

    // ---- chapters
    private IReadOnlyList<VideoChapter> _chapters = [];
    public ObservableCollection<ChapterItem> Chapters { get; } = new();
    public bool HasChapters => Chapters.Count > 0;
    [ObservableProperty] private string _chapterText = "";

    public void SetChapters(IReadOnlyList<VideoChapter> chapters)
    {
        _chapters = chapters;
        Chapters.Clear();
        foreach (var chapter in chapters)
            Chapters.Add(new ChapterItem(chapter, seconds => Engine?.SeekTo(seconds)));
        ChapterText = "";
        OnPropertyChanged(nameof(HasChapters));
    }

    // ---- smooth seek bar: the player reports its position a few times a second; the thumb glides between reports
    private double _authPosition;
    private DateTime _authAt = DateTime.UtcNow;
    private bool _authPlaying;
    private Avalonia.Threading.DispatcherTimer? _glideTimer;

    private void NoteAuthoritativePosition(MpvState state)
    {
        var first = _glideTimer is null;
        _authPosition = state.PositionSeconds;
        _authAt = DateTime.UtcNow;
        _authPlaying = state.Loaded && !state.Paused && !state.Buffering;

        if (first)
        {
            SeekValue = state.PositionSeconds;
            _glideTimer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(33), Avalonia.Threading.DispatcherPriority.Render, GlideSeek);
            _glideTimer.Start();
        }
    }

    private void GlideSeek(object? sender, EventArgs e)
    {
        if (!IsActive || _seeking) return;

        var target = _authPosition + (_authPlaying ? (DateTime.UtcNow - _authAt).TotalSeconds * SelectedSpeed : 0);
        if (SeekMax > 1) target = Math.Min(target, SeekMax);

        var gap = target - SeekValue;
        var next = SeekValue + gap * 0.3; // eases toward the target, so even a jump slides instead of snapping
        if (Math.Abs(next - SeekValue) < 0.0005) return;

        _updatingFromPlayer = true;
        try { SeekValue = next; }
        finally { _updatingFromPlayer = false; }
    }

    // ---- playback stats overlay (key I)
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatsOpacity))] private bool _showStats;
    [ObservableProperty] private string _statsText = "";
    private DateTime _lastStats = DateTime.MinValue;

    [RelayCommand]
    private void ToggleStats() => ShowStats = !ShowStats;

    private void RefreshStats()
    {
        if (!ShowStats || Engine is null || DateTime.UtcNow - _lastStats < TimeSpan.FromSeconds(1)) return;
        _lastStats = DateTime.UtcNow;
        StatsText = "PLAYBACK\n" + string.Join("\n", PlaybackStats.Read(Engine.GetProperty));
    }

    partial void OnShowStatsChanged(bool value)
    {
        if (value) { _lastStats = DateTime.MinValue; RefreshStats(); }
    }

    // ---- SponsorBlock
    private IReadOnlyList<SponsorSegment> _skipSegments = [];

    /// <summary>Shown to the user (status bar) when a segment is skipped.</summary>
    public event Action<string>? Notice;

    public void SetSkipSegments(IReadOnlyList<SponsorSegment> segments) => _skipSegments = segments;

    private static string CategoryName(string category) => category switch
    {
        "sponsor" => "a sponsor",
        "selfpromo" => "self-promotion",
        "interaction" => "a reminder to like and subscribe",
        _ => category
    };

    private void SkipSponsors(MpvState state)
    {
        if (_skipSegments.Count == 0 || _seeking || !state.Loaded || Engine is null) return;

        if (SponsorBlockService.SegmentAt(_skipSegments, state.PositionSeconds) is { } segment)
        {
            Engine.SeekTo(segment.End);
            Notice?.Invoke("Skipped " + CategoryName(segment.Category) + ".");
        }
    }

    public string SpeedText => $"{SelectedSpeed:0.##}x";

    /// <summary>Steps to the next playback speed (used by the fullscreen side rail).</summary>
    [RelayCommand]
    private void CycleSpeed()
    {
        var index = SpeedOptions.ToList().IndexOf(SelectedSpeed);
        SelectedSpeed = SpeedOptions[(index + 1) % SpeedOptions.Count];
    }

    public string PauseText => IsPaused ? "Resume" : "Pause";

    /// <summary>Icon-font glyph for the pause button: play when paused, pause while playing (solid UIcons set).</summary>
    public string PlayPauseGlyph => IsPaused ? "\uFA7F" : "\uF9FC";

    public PlayerViewModel(ShellContext ctx)
    {
        _ctx = ctx;
        _volume = Math.Clamp(ctx.Settings.EmbeddedVolume, 0, 130);

        PlayerLog.Write("--- VaultTube started; setting up the embedded player");
        PlayerLog.Write($"PlayerMode={ctx.Settings.PlayerMode}, hwdec={ctx.Settings.EmbeddedHwdec}, flipY={ctx.Settings.EmbeddedFlipY}, " +
                        $"LANG={Environment.GetEnvironmentVariable("LANG")}, session={Environment.GetEnvironmentVariable("XDG_SESSION_TYPE")}");

        try
        {
            Engine = new MpvEngine(ctx.Settings.EmbeddedHwdec, ctx.Settings.EmbeddedVolume);
            Engine.StateChanged += OnEngineState;
            Engine.LogMessage += line => PlayerLog.Write("mpv " + line);
            EmbeddedStatus = "libmpv loaded; waiting for the first video";
            PlayerLog.Write("libmpv started");
        }
        catch (Exception ex)
        {
            UnavailableReason = ex.Message;
            EmbeddedStatus = "unavailable: " + ex.Message;
            PlayerLog.Write("libmpv could not start: " + ex);
        }
    }

    public double CurrentPositionSeconds => Engine?.State.PositionSeconds ?? 0;

    /// <summary>Called from the video control (on the render thread) when OpenGL drawing can't start.</summary>
    public void ReportRenderFailure(string reason)
    {
        if (RenderFailed) return;
        RenderFailed = true;

        var detail = Engine?.RecentLog.TakeLast(3).ToList() ?? [];
        var full = detail.Count == 0 ? reason : reason + " | " + string.Join(" | ", detail);
        EmbeddedStatus = "OpenGL drawing failed: " + full;
        PlayerLog.Write("OpenGL drawing failed: " + full);

        Dispatcher.UIThread.Post(() => EmbeddedFailed?.Invoke(reason));
    }

    /// <summary>Called from the video control (on the render thread) once libmpv is drawing into the window.</summary>
    public void ReportRenderStarted()
    {
        EmbeddedStatus = "working (drawing with OpenGL)";
        PlayerLog.Write("OpenGL drawing started");
    }

    /// <summary>Plays a video in the embedded player. Completes when it ends, stops or fails to load.</summary>
    public async Task<PlaybackResult> PlayAsync(MpvLoad load, double? knownDurationSeconds, CancellationToken ct = default)
    {
        if (Engine is null) throw new InvalidOperationException(UnavailableReason ?? "The embedded player isn't available.");

        // The decoder choice in Settings applies to every new video (no restart needed).
        Engine.SetHardwareDecoder(_ctx.Settings.EmbeddedHwdec);

        var run = ++_runId;

        _updatingFromPlayer = true;
        IsActive = true;
        ShowVideo = false;
        IsPaused = false;
        IsBuffering = false;
        SeekMax = knownDurationSeconds is > 0 ? knownDurationSeconds.Value : 1;
        SeekValue = load.StartSeconds ?? 0;
        _authPosition = SeekValue;
        _authAt = DateTime.UtcNow;
        _authPlaying = false;
        TimeText = FormatTime(SeekValue, knownDurationSeconds);
        _updatingFromPlayer = false;

        try
        {
            return await Engine.LoadAsync(load, ct);
        }
        finally
        {
            // A newer video may already have taken over; only the latest run switches the player off.
            if (run == _runId)
            {
                IsActive = false;
                ShowVideo = false;
                IsBuffering = false;
            }
        }
    }

    public void Stop() => Engine?.Stop();

    // ---------------------------------------------------------------- controls

    [RelayCommand]
    private void TogglePause() => Engine?.TogglePause();

    [RelayCommand]
    private void SkipBack() => Engine?.SeekBy(-10);

    [RelayCommand]
    private void SkipForward() => Engine?.SeekBy(10);

    /// <summary>Seeks by a number of seconds (keyboard shortcuts).</summary>
    public void Nudge(double seconds) => Engine?.SeekBy(seconds);

    /// <summary>Changes the volume by a number of points (keyboard shortcuts).</summary>
    public void NudgeVolume(double points) => Volume = Math.Clamp(Volume + points, 0, 130);

    public bool IsSeeking => _seeking;

    public void BeginSeek() => _seeking = true;

    public void EndSeek()
    {
        _seeking = false;
        _authPosition = SeekValue;
        _authAt = DateTime.UtcNow;
        if (IsActive) Engine?.SeekTo(SeekValue);
    }

    partial void OnSeekValueChanged(double value)
    {
        if (_updatingFromPlayer || !IsActive) return;

        // While dragging, seek at most about ten times a second.
        if (_seekClock.ElapsedMilliseconds < 100) return;
        _seekClock.Restart();
        Engine?.SeekTo(value);
    }

    partial void OnVolumeChanged(double value)
    {
        if (_updatingFromPlayer) return;
        Engine?.SetVolume(value);
    }

    partial void OnSelectedSpeedChanged(double value) => Engine?.SetSpeed(value);

    // ---------------------------------------------------------------- state from mpv

    private void OnEngineState(MpvState state)
    {
        if (state.Loaded && DateTime.UtcNow - _lastProgress >= TimeSpan.FromSeconds(2))
        {
            _lastProgress = DateTime.UtcNow;
            ProgressChanged?.Invoke(new MpvProgress(state.PositionSeconds, state.DurationSeconds));
        }

        Dispatcher.UIThread.Post(() => ApplyState(state));
    }

    private void ApplyState(MpvState state)
    {
        if (!IsActive) return;

        _updatingFromPlayer = true;
        try
        {
            ShowVideo = state.Loaded;
            IsPaused = state.Paused;
            IsBuffering = state.Buffering;
            if (state.DurationSeconds is > 0) SeekMax = state.DurationSeconds.Value;
            NoteAuthoritativePosition(state);
            if (_chapters.Count > 0) ChapterText = VideoChapter.At(_chapters, state.PositionSeconds)?.Title ?? "";
            if (Math.Abs(Volume - state.Volume) > 0.5) Volume = state.Volume;
            TimeText = FormatTime(state.PositionSeconds, state.DurationSeconds);
            SkipSponsors(state);
            RefreshStats();
        }
        finally
        {
            _updatingFromPlayer = false;
        }
    }

    private static string FormatTime(double position, double? duration) =>
        DisplayFormat.Duration(position) + " / " + (duration is > 0 ? DisplayFormat.Duration(duration) : "--:--");

    /// <summary>Remembers the volume and stops the player. Called when the window closes.</summary>
    public void Dispose()
    {
        _ctx.Settings.EmbeddedVolume = (int)Math.Round(Volume);
        _ctx.SaveSettings();
        _glideTimer?.Stop();
        Engine?.Dispose();
    }
}
