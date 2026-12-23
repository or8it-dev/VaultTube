using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>A playlist in a drop-down: its id and a label such as "Watch later (3)".</summary>
public sealed record PlaylistOption(string Id, string Label);

/// <summary>One video row inside a playlist, with its own remove and reorder buttons.</summary>
public sealed class PlaylistVideoItemViewModel
{
    public ResultItemViewModel Row { get; }
    public IRelayCommand RemoveCommand { get; }
    public IRelayCommand MoveUpCommand { get; }
    public IRelayCommand MoveDownCommand { get; }

    public PlaylistVideoItemViewModel(PlaylistVideo video, PlaylistsViewModel owner)
    {
        Row = new ResultItemViewModel(video.ToSearchResult());
        var id = video.VideoId;
        RemoveCommand = new RelayCommand(() => owner.RemoveVideo(id));
        MoveUpCommand = new RelayCommand(() => owner.MoveVideo(id, -1));
        MoveDownCommand = new RelayCommand(() => owner.MoveVideo(id, 1));
    }
}

/// <summary>
/// The Playlists tab (local playlists plus Watch later) and the "add to playlist" controls on the video page.
/// </summary>
public partial class PlaylistsViewModel : ObservableObject
{
    private readonly ShellContext _ctx;
    private readonly PlaylistStore _store = new();
    private bool _refreshing;

    public ObservableCollection<PlaylistOption> Lists { get; } = new();
    public ObservableCollection<PlaylistVideoItemViewModel> Videos { get; } = new();

    /// <summary>The playlist shown in the Playlists tab.</summary>
    [ObservableProperty] private PlaylistOption? _selectedList;

    /// <summary>The playlist the video page's "Add" button adds to.</summary>
    [ObservableProperty] private PlaylistOption? _addTarget;

    [ObservableProperty] private PlaylistVideoItemViewModel? _selectedVideo;
    [ObservableProperty] private string _nameText = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEditList))] private bool _hasList;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEditList))] private bool _isWatchLater = true;

    /// <summary>Rename and Delete are available for every list except Watch later.</summary>
    public bool CanEditList => HasList && !IsWatchLater;

    public PlaylistsViewModel(ShellContext ctx)
    {
        _ctx = ctx;
        Refresh(PlaylistStore.WatchLaterId, PlaylistStore.WatchLaterId);
    }

    partial void OnSelectedListChanged(PlaylistOption? value)
    {
        if (_refreshing) return;
        ShowSelected();
    }

    partial void OnSelectedVideoChanged(PlaylistVideoItemViewModel? value)
    {
        if (value is null) return;

        _ctx.OpenVideo(value.Row.Result.Url);
        Dispatcher.UIThread.Post(() => SelectedVideo = null);
    }

    // ---------------------------------------------------------------- the video page

    /// <summary>Adds a video to the playlist chosen on the video page. Call on the UI thread.</summary>
    public string AddToChosen(VideoInfo video) => AddTo(AddTarget?.Id, video);

    /// <summary>Adds a video to Watch later. Call on the UI thread.</summary>
    public string AddToWatchLater(VideoInfo video) => AddTo(PlaylistStore.WatchLaterId, video);

    private string AddTo(string? playlistId, VideoInfo video)
    {
        if (playlistId is null) return "Choose a playlist first.";

        var name = _store.Get(playlistId)?.Name ?? "the playlist";
        var result = _store.AddVideo(playlistId, video.Id, video.Title, video.Channel, video.DurationSeconds, DateTimeOffset.UtcNow);

        if (result == AddToPlaylistResult.Added)
        {
            _store.Save();
            RefreshKeepingSelection();
        }

        return result switch
        {
            AddToPlaylistResult.Added => $"Added to {name}.",
            AddToPlaylistResult.AlreadyThere => $"Already in {name}.",
            AddToPlaylistResult.Full => $"{name} is full ({PlaylistStore.MaxVideosPerPlaylist} videos).",
            AddToPlaylistResult.NoSuchPlaylist => "That playlist no longer exists.",
            _ => "This video can't be added."
        };
    }

    // ---------------------------------------------------------------- the Playlists tab

    [RelayCommand]
    private void Create()
    {
        var list = _store.Create(NameText);
        if (list is null)
        {
            Message = $"Enter a new name of up to {PlaylistStore.MaxNameLength} characters (names can't repeat, and there is a limit of {PlaylistStore.MaxPlaylists} playlists).";
            return;
        }

        _store.Save();
        NameText = "";
        Message = $"Created \"{list.Name}\".";
        Refresh(list.Id, AddTarget?.Id);
    }

    [RelayCommand]
    private void Rename()
    {
        if (SelectedList is not { } selected || !CanEditList) return;

        if (!_store.Rename(selected.Id, NameText))
        {
            Message = "Enter a different name for this playlist (names can't repeat).";
            return;
        }

        _store.Save();
        NameText = "";
        Message = "Renamed.";
        RefreshKeepingSelection();
    }

    [RelayCommand]
    private void Delete()
    {
        if (SelectedList is not { } selected || !CanEditList) return;

        var name = _store.Get(selected.Id)?.Name ?? "the playlist";
        if (_store.Delete(selected.Id))
        {
            _store.Save();
            Message = $"Deleted \"{name}\".";
            Refresh(PlaylistStore.WatchLaterId, AddTarget?.Id);
        }
    }

    internal void RemoveVideo(string videoId)
    {
        if (SelectedList is not { } selected) return;

        if (_store.RemoveVideo(selected.Id, videoId))
        {
            _store.Save();
            RefreshKeepingSelection();
        }
    }

    internal void MoveVideo(string videoId, int delta)
    {
        if (SelectedList is not { } selected) return;

        if (_store.Move(selected.Id, videoId, delta))
        {
            _store.Save();
            ShowSelected();
        }
    }

    // ---------------------------------------------------------------- showing the lists

    private void RefreshKeepingSelection() => Refresh(SelectedList?.Id, AddTarget?.Id);

    private void Refresh(string? selectId, string? addTargetId)
    {
        _refreshing = true;
        try
        {
            Lists.Clear();
            foreach (var list in _store.Playlists)
                Lists.Add(new PlaylistOption(list.Id, $"{list.Name} ({list.Videos.Count})"));

            SelectedList = Lists.FirstOrDefault(l => l.Id == selectId) ?? Lists[0];
            AddTarget = Lists.FirstOrDefault(l => l.Id == addTargetId) ?? Lists[0];
        }
        finally
        {
            _refreshing = false;
        }

        ShowSelected();
    }

    private void ShowSelected()
    {
        SelectedVideo = null;
        Videos.Clear();

        var list = SelectedList is { } selected ? _store.Get(selected.Id) : null;
        HasList = list is not null;
        IsWatchLater = list?.IsWatchLater ?? true;
        if (list is null) return;

        foreach (var video in list.Videos)
        {
            var item = new PlaylistVideoItemViewModel(video, this);
            Videos.Add(item);
            _ = item.Row.LoadThumbnailAsync();
        }
    }
}
