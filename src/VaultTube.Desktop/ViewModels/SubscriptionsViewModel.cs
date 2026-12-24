using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;
using VaultTube.Core.Services;
using VaultTube.Desktop.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>
/// The Feed and Subscriptions tabs. Channels are followed locally (no Google sign-in); new uploads are found
/// by polling each channel's public feed, and shown as desktop notifications.
/// </summary>
public partial class SubscriptionsViewModel : ObservableObject, IDisposable
{
    private readonly ShellContext _ctx;
    private readonly SubscriptionStore _store = new();
    private readonly HttpClient _http = FeedService.CreateHttpClient();
    private readonly FeedPoller _poller;
    private readonly ShortsFilter _shorts;

    /// <summary>Raised after the feed list has been replaced.</summary>
    public event Action? FeedUpdated;
    private readonly NotificationService _notifier = new();
    private readonly CancellationTokenSource _cts = new();
    private int _refreshing;

    /// <summary>Raised when the set of subscribed channels changes, so the video page can update its button.</summary>
    public event Action? Changed;

    public ObservableCollection<SubscriptionItemViewModel> Channels { get; } = new();
    public ObservableCollection<ResultItemViewModel> Feed { get; } = new();

    [ObservableProperty] private string _addText = "";
    [ObservableProperty] private ResultItemViewModel? _selectedFeedItem;
    [ObservableProperty] private bool _isRefreshing;
    [ObservableProperty] private string _feedInfo = "No subscriptions yet.";
    [ObservableProperty] private bool _notificationsEnabled;

    public SubscriptionsViewModel(ShellContext ctx)
    {
        _ctx = ctx;
        _notificationsEnabled = ctx.Settings.NotificationsEnabled;
        _poller = new FeedPoller(_store, FetchChannelAsync);
        _shorts = new ShortsFilter(_http);

        ReloadChannels();
        _ = PollLoopAsync(_cts.Token);
    }

    partial void OnNotificationsEnabledChanged(bool value)
    {
        _ctx.Settings.NotificationsEnabled = value;
        _ctx.SaveSettings();
    }

    partial void OnSelectedFeedItemChanged(ResultItemViewModel? value)
    {
        if (value is not null)
            _ctx.OpenVideo(value.Result.Url);
    }

    public bool IsSubscribed(string channelId) => _store.IsSubscribed(channelId);

    /// <summary>Subscribes, or unsubscribes if already subscribed (used by the video page button).</summary>
    public void Toggle(string channelId, string name)
    {
        if (_store.IsSubscribed(channelId))
        {
            _store.Remove(channelId);
            _ctx.SetStatus($"Unsubscribed from {name}.");
        }
        else
        {
            _store.Add(channelId, name);
            _ctx.SetStatus($"Subscribed to {name}. You'll be notified about new uploads.");
        }

        AfterChange();
    }

    public void Remove(SubscriptionItemViewModel item)
    {
        _store.Remove(item.ChannelId);
        _ctx.SetStatus($"Unsubscribed from {item.Name}.");
        AfterChange();
    }

    public void SetNotify(SubscriptionItemViewModel item, bool notify) =>
        _store.SetNotify(item.ChannelId, notify);

    /// <summary>Imports a Google Takeout subscriptions.csv.</summary>
    public void ImportCsv(string csv)
    {
        var parsed = TakeoutCsv.Parse(csv);
        if (parsed.Count == 0)
        {
            _ctx.SetStatus("No channels found in that file. Use subscriptions.csv from Google Takeout.");
            return;
        }

        var added = _store.AddRange(parsed);
        _ctx.SetStatus($"Imported {added} new channel(s); {parsed.Count - added} were already subscribed.");
        AfterChange();
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var lookup = ChannelInput.Parse(AddText);
        if (lookup is null)
        {
            _ctx.SetStatus("Enter a channel link (youtube.com/@name or /channel/UC...), an @handle, or a channel ID.");
            return;
        }

        try
        {
            string id;
            string name;

            if (lookup.ChannelId is { } direct)
            {
                id = direct;
                name = await TryGetChannelNameAsync(direct) ?? direct;
            }
            else
            {
                var ytDlp = _ctx.GetYtDlp();
                if (ytDlp is null) return;

                _ctx.SetStatus("Looking up channel...");
                var info = await ytDlp.GetChannelAsync(lookup.ResolveUrl!, _cts.Token);
                id = info.Id;
                name = info.Name;
            }

            var added = _store.Add(id, name);
            _ctx.SetStatus(added ? $"Subscribed to {name}." : $"You're already subscribed to {name}.");
            AddText = "";
            AfterChange();
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
        catch (Exception ex)
        {
            _ctx.SetStatus(ex.Message);
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => RefreshCoreAsync(_cts.Token);

    public void Dispose()
    {
        _cts.Cancel();
        _http.Dispose();
    }

    // ---------------------------------------------------------------- internals

    private void AfterChange()
    {
        ReloadChannels();
        Changed?.Invoke();
        _ = RefreshCoreAsync(_cts.Token); // a newly added channel's first check also records what it already has
    }

    private void ReloadChannels()
    {
        Channels.Clear();
        foreach (var subscription in _store.Channels.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            Channels.Add(new SubscriptionItemViewModel(subscription, this));

        if (Channels.Count == 0)
        {
            Feed.Clear();
            FeedInfo = "No subscriptions yet. Add a channel in the Subscriptions tab, or press Subscribe on a video.";
        }
    }

    /// <summary>Reads the public feed; if YouTube refuses it, falls back to listing the channel with yt-dlp.</summary>
    private async Task<IReadOnlyList<FeedEntry>> FetchChannelAsync(string channelId, CancellationToken ct)
    {
        try
        {
            return await FeedService.FetchAsync(_http, channelId, ct);
        }
        catch (Exception feedError) when (feedError is not OperationCanceledException)
        {
            var ytDlp = _ctx.FindYtDlp() is { } path ? new YtDlpService(path) : null;
            if (ytDlp is null) throw;

            try
            {
                return await ytDlp.GetChannelVideosAsync(channelId, 15, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidOperationException($"{feedError.Message} yt-dlp also failed: {ex.Message}", ex);
            }
        }
    }

    private async Task<string?> TryGetChannelNameAsync(string channelId)
    {
        try
        {
            var entries = await FetchChannelAsync(channelId, _cts.Token);
            return entries.FirstOrDefault()?.ChannelName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct); // let the window appear first

            while (!ct.IsCancellationRequested)
            {
                await RefreshCoreAsync(ct);

                var minutes = Math.Clamp(_ctx.Settings.FeedPollMinutes, 5, 720);
                await Task.Delay(TimeSpan.FromMinutes(minutes), ct);
            }
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
    }

    private async Task RefreshCoreAsync(CancellationToken ct)
    {
        // Only one check at a time; a manual refresh during a background check is simply skipped.
        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0) return;

        Dispatcher.UIThread.Post(() => IsRefreshing = true);
        try
        {
            if (_store.Channels.Count == 0) return;

            var result = await _poller.PollAsync(ct);
            if (_ctx.Settings.HideShorts)
            {
                var entries = await _shorts.RemoveAsync(result.Entries, ct: ct);
                var fresh = await _shorts.RemoveAsync(result.NewEntries, ct: ct);
                result = result with { Entries = entries, NewEntries = fresh };
            }
            Dispatcher.UIThread.Post(() => ApplyFeed(result));
            Notify(result.NewEntries);
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
        catch (Exception ex)
        {
            _ctx.SetStatus("Couldn't check subscriptions: " + ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
            Dispatcher.UIThread.Post(() => IsRefreshing = false);
        }
    }

    private void ApplyFeed(PollResult result)
    {
        SelectedFeedItem = null;
        Feed.Clear();

        foreach (var entry in result.Entries)
        {
            var item = new ResultItemViewModel(entry.ToSearchResult());
            Feed.Add(item);
            _ = item.LoadThumbnailAsync();
        }

        FeedInfo = $"{Channels.Count} channel(s)  ·  updated {DateTime.Now:t}" +
                   (result.FailedChannels > 0 ? $"  ·  {result.FailedChannels} couldn't be checked: {result.FirstError}" : "");

        if (result.NewEntries.Count > 0)
            _ctx.SetStatus($"{result.NewEntries.Count} new video(s) from your subscriptions.");

        FeedUpdated?.Invoke();
    }

    private void Notify(IReadOnlyList<FeedEntry> fresh)
    {
        if (fresh.Count == 0 || !NotificationsEnabled || !_notifier.IsSupported) return;

        foreach (var entry in fresh.Take(5))
        {
            var url = "https://www.youtube.com/watch?v=" + entry.VideoId;
            _ = _notifier.ShowAsync(
                entry.ChannelName ?? "New video",
                entry.Title,
                () => Dispatcher.UIThread.Post(() => _ctx.OpenVideo(url)));
        }

        if (fresh.Count > 5)
            _ = _notifier.ShowAsync("VaultTube", $"{fresh.Count - 5} more new videos from your subscriptions.");
    }
}
