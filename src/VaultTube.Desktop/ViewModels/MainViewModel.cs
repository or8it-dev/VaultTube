using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly SettingsService _settingsService = new();
    private readonly AppSettings _settings;
    private MpvPlayerService? _player;
    private VideoInfo? _video;

    public CodecPreference[] CodecOptions { get; } = Enum.GetValues<CodecPreference>();
    public SmoothnessMode[] SmoothnessOptions { get; } = Enum.GetValues<SmoothnessMode>();

    [ObservableProperty] private string _url = "";
    [ObservableProperty] private string _status = "Paste a YouTube link and press Load.";
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private string _selectedFormats = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private CodecPreference _codec;
    [ObservableProperty] private SmoothnessMode _smoothness;

    public MainViewModel()
    {
        _settings = _settingsService.Load();

        // Assign backing fields directly so loading doesn't trigger a save.
        _codec = _settings.Codec;
        _smoothness = _settings.Smoothness;
    }

    partial void OnCodecChanged(CodecPreference value)
    {
        _settings.Codec = value;
        _settingsService.Save(_settings);
        UpdateSelection();
    }

    partial void OnSmoothnessChanged(SmoothnessMode value)
    {
        _settings.Smoothness = value;
        _settingsService.Save(_settings);
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (IsBusy) return;

        var ytDlpPath = ToolLocator.Find("yt-dlp", _settings.YtDlpPath);
        if (ytDlpPath is null)
        {
            Status = "yt-dlp was not found. Install it (and a JavaScript runtime such as Deno) or set YtDlpPath in " +
                     _settingsService.FilePath;
            return;
        }

        IsBusy = true;
        Status = "Fetching video info...";
        try
        {
            var service = new YtDlpService(ytDlpPath);
            _video = await service.GetVideoInfoAsync(Url);

            Title = _video.Title;
            Details = BuildDetails(_video);
            UpdateSelection();
            Status = "Ready. Press Play.";
        }
        catch (Exception ex)
        {
            _video = null;
            Title = "";
            Details = "";
            SelectedFormats = "";
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PlayAsync()
    {
        if (_video is null)
        {
            Status = "Load a video first.";
            return;
        }

        var mpvPath = ToolLocator.Find("mpv", _settings.MpvPath);
        if (mpvPath is null)
        {
            Status = "mpv was not found. Install mpv or set MpvPath in " + _settingsService.FilePath;
            return;
        }

        var request = BuildRequest(_video);
        if (request is null)
        {
            Status = "No playable streams were found for this video.";
            return;
        }

        _player ??= new MpvPlayerService(mpvPath);
        Status = "Playing in mpv...";
        try
        {
            await _player.PlayAsync(request, Smoothness);
            Status = "Playback finished.";
        }
        catch (OperationCanceledException)
        {
            Status = "Playback stopped.";
        }
        catch (Exception ex)
        {
            Status = "Playback failed: " + ex.Message;
        }
    }

    [RelayCommand]
    private void Stop()
    {
        _player?.Stop();
        Status = "Playback stopped.";
    }

    private PlaybackRequest? BuildRequest(VideoInfo video)
    {
        var videoFormat = FormatSelector.PickVideo(video.Formats, Codec, _settings.MaxHeight);
        var audioFormat = FormatSelector.PickAudio(video.Formats);

        if (videoFormat?.Url is not null)
            return new PlaybackRequest(videoFormat.Url, audioFormat?.Url, video.Title, video.UserAgent);

        // Some sites only offer combined streams.
        var combined = FormatSelector.PickCombined(video.Formats, _settings.MaxHeight);
        return combined?.Url is null
            ? null
            : new PlaybackRequest(combined.Url, null, video.Title, video.UserAgent);
    }

    private void UpdateSelection()
    {
        if (_video is null) return;

        var videoFormat = FormatSelector.PickVideo(_video.Formats, Codec, _settings.MaxHeight);
        var audioFormat = FormatSelector.PickAudio(_video.Formats);

        if (videoFormat is null)
        {
            var combined = FormatSelector.PickCombined(_video.Formats, _settings.MaxHeight);
            SelectedFormats = combined is null ? "No playable streams found." : $"Stream: {combined.Label}";
            return;
        }

        SelectedFormats = $"Video: {videoFormat.Label}   |   Audio: {audioFormat?.Label ?? "none"}";
    }

    private static string BuildDetails(VideoInfo video)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(video.Channel)) parts.Add(video.Channel!);
        if (video.DurationSeconds is { } seconds)
            parts.Add(TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss"));
        return string.Join("  ·  ", parts);
    }
}
