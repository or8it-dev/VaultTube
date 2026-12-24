using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>A channel's profile page: who it is, a Subscribe button and its latest videos.</summary>
public partial class ChannelPageViewModel : ObservableObject
{
    private readonly ShellContext _ctx;
    private readonly SubscriptionsViewModel _subscriptions;
    private CancellationTokenSource? _cts;
    private string? _channelId;
    private int _count = 30;

    public ObservableCollection<ResultItemViewModel> Videos { get; } = new();

    [ObservableProperty] private bool _hasChannel;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _initial = "?";
    [ObservableProperty] private IBrush _avatarBrush = Brushes.Gray;
    [ObservableProperty] private string _about = "";
    [ObservableProperty] private string _followers = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _subscribeText = "Subscribe";
    [ObservableProperty] private bool _canLoadMore;
    [ObservableProperty] private ResultItemViewModel? _selectedVideo;

    public ChannelPageViewModel(ShellContext ctx, SubscriptionsViewModel subscriptions)
    {
        _ctx = ctx;
        _subscriptions = subscriptions;
    }

    public async Task OpenAsync(string channelId, string? knownName)
    {
        if (!YouTubeIds.IsChannelId(channelId)) return;

        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();

        _channelId = channelId;
        _count = 30;
        Videos.Clear();
        SetIdentity(knownName ?? "");
        About = "";
        Followers = "";
        Message = "";
        CanLoadMore = false;
        HasChannel = true;
        RefreshSubscribeState();

        await LoadAsync(cts);
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_channelId is null || _count >= 100) return;
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _count = Math.Min(100, _count + 30);
        await LoadAsync(cts);
    }

    private async Task LoadAsync(CancellationTokenSource cts)
    {
        var ytDlp = _ctx.GetYtDlp();
        if (ytDlp is null || _channelId is null) return;

        IsLoading = true;
        Message = "";
        try
        {
            var page = await ytDlp.GetChannelPageAsync(_channelId, _count, cts.Token);
            if (cts.IsCancellationRequested) return;

            SetIdentity(page.Name);
            About = (page.Description ?? "").Trim();
            Followers = page.FollowerCount is { } n ? FormatCount(n) + " subscribers" : "";

            var videos = _ctx.Settings.HideShorts ? ShortsFilter.Remove(page.Videos) : page.Videos;
            var known = Videos.Select(v => v.Result.Id).ToHashSet();
            foreach (var video in videos.Where(v => known.Add(v.Id)))
            {
                var item = new ResultItemViewModel(video);
                Videos.Add(item);
                _ = item.LoadThumbnailAsync();
            }

            CanLoadMore = page.Videos.Count >= _count && _count < 100;
            if (Videos.Count == 0) Message = "No videos found on this channel.";
        }
        catch (OperationCanceledException)
        {
            // A newer channel was opened.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested) Message = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) IsLoading = false;
        }
    }

    private void SetIdentity(string name)
    {
        Name = name;
        Initial = name.Trim().Length > 0 ? name.Trim()[..1].ToUpperInvariant() : "?";
        AvatarBrush = new SolidColorBrush(Color.Parse(AvatarPalette.For(name)));
    }

    public void RefreshSubscribeState() =>
        SubscribeText = _channelId is not null && _subscriptions.IsSubscribed(_channelId) ? "Subscribed" : "Subscribe";

    [RelayCommand]
    private void ToggleSubscribe()
    {
        if (_channelId is null) return;
        _subscriptions.Toggle(_channelId, Name.Length > 0 ? Name : _channelId);
        RefreshSubscribeState();
    }

    partial void OnSelectedVideoChanged(ResultItemViewModel? value)
    {
        if (value is null) return;
        _ctx.OpenVideo(value.Result.Url);
        SelectedVideo = null;
    }

    private static string FormatCount(long count)
    {
        double n = count;
        return n switch
        {
            >= 1_000_000_000 => (n / 1_000_000_000).ToString("0.#", CultureInfo.InvariantCulture) + "B",
            >= 1_000_000 => (n / 1_000_000).ToString("0.#", CultureInfo.InvariantCulture) + "M",
            >= 1_000 => (n / 1_000).ToString("0.#", CultureInfo.InvariantCulture) + "K",
            _ => n.ToString("0", CultureInfo.InvariantCulture)
        };
    }
}
