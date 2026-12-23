using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>Downloads channel feeds. The host is fixed and the channel ID is validated, so nothing else can be requested.</summary>
public static class FeedService
{
    private const long MaxFeedBytes = 2_000_000;

    public static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (X11; Linux x86_64; rv:128.0) Gecko/20100101 Firefox/128.0");
        return http;
    }

    public static string FeedUrl(string channelId) =>
        "https://www.youtube.com/feeds/videos.xml?channel_id=" + channelId;

    public static async Task<IReadOnlyList<FeedEntry>> FetchAsync(HttpClient http, string channelId, CancellationToken ct)
    {
        if (!YouTubeIds.IsChannelId(channelId))
            throw new ArgumentException("Not a valid channel ID.", nameof(channelId));

        using var response = await http.GetAsync(FeedUrl(channelId), HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"YouTube's feed answered {(int)response.StatusCode} {response.ReasonPhrase}.");

        if (response.Content.Headers.ContentLength is > MaxFeedBytes)
            throw new InvalidDataException("The feed is unexpectedly large.");

        var xml = await response.Content.ReadAsStringAsync(ct);
        return FeedParser.Parse(xml);
    }
}
