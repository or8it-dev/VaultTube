using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>The History tab: what you played, newest first. Click a video to open it again.</summary>
public partial class HistoryViewModel : ObservableObject
{
    private readonly ShellContext _ctx;
    private readonly WatchHistory _history;

    public ObservableCollection<ResultItemViewModel> Items { get; } = new();

    [ObservableProperty] private ResultItemViewModel? _selectedItem;
    [ObservableProperty] private string _info = "Nothing played yet.";

    public HistoryViewModel(ShellContext ctx, WatchHistory history)
    {
        _ctx = ctx;
        _history = history;
        Refresh();
    }

    partial void OnSelectedItemChanged(ResultItemViewModel? value)
    {
        if (value is null) return;

        _ctx.OpenVideo(value.Result.Url);

        // Clear the selection afterwards so the same video can be opened again.
        Dispatcher.UIThread.Post(() => SelectedItem = null);
    }

    /// <summary>Rebuilds the list from the history file. Call on the UI thread.</summary>
    public void Refresh()
    {
        SelectedItem = null;
        Items.Clear();

        foreach (var entry in _history.Entries)
        {
            var item = new ResultItemViewModel(entry.ToSearchResult());
            Items.Add(item);
            _ = item.LoadThumbnailAsync();
        }

        Info = Items.Count == 0 ? "Nothing played yet." : $"{Items.Count} video(s), newest first.";
    }

    [RelayCommand]
    private void Clear()
    {
        _history.Clear();
        _history.Save();
        Refresh();
    }
}
