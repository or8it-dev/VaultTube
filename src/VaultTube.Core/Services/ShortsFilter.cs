using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>
/// Works out which videos are YouTube Shorts so the "Hide Shorts" setting can remove them.
/// Search results are judged by length and hashtag; feed entries (which carry no length) are asked
/// of YouTube itself, once per video, through <see cref="IsShortAsync"/>.
/// </summary>
public sealed partial class ShortsFilter
{
    /// <summary>Shorts used to be capped at 60 seconds; this is the length at or under which a video is treated as one.</summary>
    public const double MaxShortSeconds = 60;

    private const int MaxParallel = 8;

    private readonly HttpClient? _http;
    private readonly ConcurrentDictionary<string, bool> _known = new();

    public ShortsFilter(HttpClient? http = null) => _http = http;

    /// <summary>True when the link points at the Shorts player (youtube.com/shorts/ID).</summary>
    public static bool IsShortsUrl(string? text) =>
        text is not null && ShortsUrlRegex().IsMatch(text);

    /// <summary>A quick guess from what a search result already tells us.</summary>
    public static bool LooksLikeShort(SearchResult result) =>
        result.DurationSeconds is > 0 and <= MaxShortSeconds
        || HashtagRegex().IsMatch(result.Title);

    /// <summary>Same guess for a feed entry, which has only a title.</summary>
    public static bool LooksLikeShort(FeedEntry entry) =>
        HashtagRegex().IsMatch(entry.Title);

    public static IReadOnlyList<SearchResult> Remove(IReadOnlyList<SearchResult> results) =>
        results.Where(r => !LooksLikeShort(r)).ToList();

    /// <summary>
    /// Asks YouTube whether a video is a Short: /shorts/ID stays put for Shorts and bounces to /watch for
    /// everything else. A network error counts as "not a Short" and isn't remembered, so the video stays visible.
    /// </summary>
    public async Task<bool> IsShortAsync(string videoId, CancellationToken ct = default)
    {
        if (!YouTubeIds.IsVideoId(videoId)) return false;
        if (_known.TryGetValue(videoId, out var cached)) return cached;
        if (_http is null) return false;

        try
        {
            var uri = new Uri("https://www.youtube.com/shorts/" + videoId);
            using var request = new HttpRequestMessage(HttpMethod.Head, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            var code = (int)response.StatusCode;
            if (code >= 300 && code < 400) return Remember(videoId, false);
            if (!response.IsSuccessStatusCode) return false;

            var finalUri = response.RequestMessage?.RequestUri ?? uri;
            return Remember(videoId, finalUri.AbsolutePath.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool Remember(string id, bool isShort)
    {
        _known[id] = isShort;
        return isShort;
    }

    /// <summary>Drops the Shorts from a feed. Only videos from the last <paramref name="withinDays"/> days are checked online.</summary>
    public async Task<IReadOnlyList<FeedEntry>> RemoveAsync(IReadOnlyList<FeedEntry> entries, int withinDays = 30, CancellationToken ct = default)
    {
        var keep = new ConcurrentDictionary<string, bool>();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-withinDays);

        await Parallel.ForEachAsync(
            entries,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = ct },
            async (entry, token) =>
            {
                var isShort = LooksLikeShort(entry);
                if (!isShort && (entry.Published is null || entry.Published >= cutoff))
                    isShort = await IsShortAsync(entry.VideoId, token);
                keep[entry.VideoId] = !isShort;
            });

        return entries.Where(e => keep.GetValueOrDefault(e.VideoId, true)).ToList();
    }

    [GeneratedRegex(@"(?:youtube\.com|youtu\.be)/shorts/", RegexOptions.IgnoreCase)]
    private static partial Regex ShortsUrlRegex();

    [GeneratedRegex(@"(?<![\p{L}\p{N}_])#shorts?(?![\p{L}\p{N}_])", RegexOptions.IgnoreCase)]
    private static partial Regex HashtagRegex();
}
