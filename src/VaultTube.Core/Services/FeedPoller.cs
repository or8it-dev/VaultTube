using System.Collections.Concurrent;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

public sealed record PollResult(
    /// <summary>Recent videos from every channel, newest first (capped).</summary>
    IReadOnlyList<FeedEntry> Entries,
    /// <summary>Videos that appeared since the last poll on channels that have notifications on.</summary>
    IReadOnlyList<FeedEntry> NewEntries,
    int FailedChannels,
    /// <summary>Why the first failing channel failed, for the status line. Null when nothing failed.</summary>
    string? FirstError = null);

/// <summary>
/// Checks every subscribed channel and works out which videos are new. A channel's first poll only
/// records what is already there, so subscribing never floods you with notifications.
/// </summary>
public sealed class FeedPoller
{
    private const int MaxEntries = 60;
    private const int MaxParallel = 4;

    private readonly SubscriptionStore _store;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<FeedEntry>>> _fetch;

    public FeedPoller(SubscriptionStore store, Func<string, CancellationToken, Task<IReadOnlyList<FeedEntry>>> fetch)
    {
        _store = store;
        _fetch = fetch;
    }

    public async Task<PollResult> PollAsync(CancellationToken ct = default)
    {
        var channels = _store.Channels;
        var fetched = new ConcurrentBag<(Subscription Channel, IReadOnlyList<FeedEntry> Entries)>();
        var failed = 0;
        string? firstError = null;

        await Parallel.ForEachAsync(
            channels,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = ct },
            async (channel, token) =>
            {
                try
                {
                    fetched.Add((channel, await _fetch(channel.ChannelId, token)));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref failed);
                    Interlocked.CompareExchange(ref firstError, ex.Message, null);
                }
            });

        var all = new List<FeedEntry>();
        var fresh = new List<FeedEntry>();

        // Applied one channel at a time so the store is never updated concurrently.
        foreach (var (channel, entries) in fetched)
        {
            var wasKnown = _store.HasSeen(channel.ChannelId);
            var seen = _store.GetSeen(channel.ChannelId);

            _store.RecordSeen(channel.ChannelId, entries.Select(e => e.VideoId));
            all.AddRange(entries);

            if (wasKnown && channel.Notify)
                fresh.AddRange(entries.Where(e => !seen.Contains(e.VideoId)));
        }

        _store.Save();

        return new PollResult(Newest(all).Take(MaxEntries).ToList(), Newest(fresh).ToList(), failed, firstError);
    }

    private static IEnumerable<FeedEntry> Newest(IEnumerable<FeedEntry> entries) =>
        entries
            .GroupBy(e => e.VideoId)
            .Select(g => g.First())
            .OrderByDescending(e => e.Published ?? DateTimeOffset.MinValue);
}
