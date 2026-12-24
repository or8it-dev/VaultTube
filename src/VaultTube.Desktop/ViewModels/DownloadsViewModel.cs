using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Services;
using VaultTube.Desktop.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>The Downloads tab: a one-at-a-time queue of yt-dlp downloads.</summary>
public partial class DownloadsViewModel : ObservableObject, IDisposable
{
    private readonly ShellContext _ctx;
    private readonly Dictionary<Guid, DownloadItemViewModel> _items = new();
    private DownloadQueue? _queue;
    private string? _queuePath;

    public ObservableCollection<DownloadItemViewModel> Items { get; } = new();
    public IReadOnlyList<DownloadPresetOption> PresetOptions => DownloadPresetOption.All;

    [ObservableProperty] private DownloadPresetOption? _selectedPreset;

    public string FolderPath =>
        _ctx.Settings.DownloadFolder is { Length: > 0 } folder ? folder : AppPaths.DefaultDownloadDir();

    public DownloadsViewModel(ShellContext ctx)
    {
        _ctx = ctx;

        // Assign the backing field so loading the saved preset doesn't trigger a save.
        _selectedPreset = PresetOptions.FirstOrDefault(p => p.Preset == ctx.Settings.DownloadPreset) ?? PresetOptions[0];
    }

    partial void OnSelectedPresetChanged(DownloadPresetOption? value)
    {
        if (value is null) return;

        _ctx.Settings.DownloadPreset = value.Preset;
        _ctx.SaveSettings();
    }

    /// <summary>Adds a download to the queue. Returns false (after showing a message) if it couldn't be queued.</summary>
    public bool Enqueue(string url, string title)
    {
        var ytDlpPath = _ctx.FindYtDlp();
        if (ytDlpPath is null)
        {
            _ctx.SetStatus("yt-dlp was not found. Install it or set YtDlpPath in " + _ctx.SettingsService.FilePath);
            return false;
        }

        if (_queue is null || _queuePath != ytDlpPath)
        {
            if (_queue is not null)
            {
                _queue.JobChanged -= OnJobChanged;
                _queue.Dispose();
            }

            _queue = new DownloadQueue(ytDlpPath);
            _queue.JobChanged += OnJobChanged;
            _queuePath = ytDlpPath;
        }

        var preset = (SelectedPreset ?? PresetOptions[0]).Preset;
        var options = new DownloadOptions(
            FolderPath,
            preset,
            _ctx.Settings.Codec,
            _ctx.Settings.EmbedThumbnail,
            _ctx.Settings.MaxHeight,
            _ctx.Settings.AudioLanguage,
            _ctx.Settings.FilenameTemplate);

        try
        {
            var job = _queue.Enqueue(url, title, options);
            var item = new DownloadItemViewModel(job, this);
            _items[job.Id] = item;
            Items.Insert(0, item);

            _ctx.SetStatus($"Queued download: {title}");
            return true;
        }
        catch (ArgumentException ex)
        {
            _ctx.SetStatus(ex.Message);
            return false;
        }
    }

    public void Cancel(DownloadItemViewModel item) => _queue?.Cancel(item.Job);

    public void Remove(DownloadItemViewModel item)
    {
        if (!item.Job.IsFinished)
            _queue?.Cancel(item.Job);

        _items.Remove(item.Job.Id);
        Items.Remove(item);
    }

    [RelayCommand]
    public void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
        }
        catch (Exception)
        {
            // Opening a missing folder simply does nothing.
        }

        PlatformLauncher.OpenFolder(FolderPath);
    }

    [RelayCommand]
    private void ClearFinished()
    {
        foreach (var item in Items.Where(i => i.IsFinished).ToList())
        {
            _items.Remove(item.Job.Id);
            Items.Remove(item);
        }
    }

    public void Dispose()
    {
        if (_queue is null) return;

        _queue.JobChanged -= OnJobChanged;
        _queue.Dispose(); // also stops any running yt-dlp process
        _queue = null;
    }

    // JobChanged fires on a background thread, so hop to the UI thread before touching bound properties.
    private void OnJobChanged(DownloadJob job) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_items.TryGetValue(job.Id, out var item))
                item.Refresh();
        });
}
