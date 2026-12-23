using System.Text.RegularExpressions;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>Turns the chosen formats into what mpv needs. Pure logic, no I/O.</summary>
public static partial class PlaybackPlanner
{
    // Headers mpv/ffmpeg manage themselves, or that would break the request if copied.
    private static readonly HashSet<string> SkippedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "User-Agent", // passed separately via --user-agent
        "Accept-Encoding",
        "Host",
        "Content-Length",
        "Connection",
        "Transfer-Encoding"
    };

    /// <summary>
    /// Direct-stream request. The video stream's own User-Agent and headers win over the video-level ones,
    /// because streams resolved through different YouTube clients can require different values.
    /// </summary>
    public static PlaybackRequest? BuildRequest(
        VideoInfo info,
        StreamFormat? video,
        StreamFormat? audio,
        StreamFormat? combined)
    {
        if (video?.Url is { } videoUrl)
        {
            return new PlaybackRequest(
                videoUrl,
                audio?.Url,
                info.Title,
                video.UserAgent ?? info.UserAgent,
                MergeHeaders(video, audio));
        }

        if (combined?.Url is { } url)
        {
            return new PlaybackRequest(
                url,
                null,
                info.Title,
                combined.UserAgent ?? info.UserAgent,
                MergeHeaders(combined));
        }

        return null;
    }

    /// <summary>Request for mpv's yt-dlp hook, keeping the user's chosen quality where possible.</summary>
    public static YtdlFallbackRequest BuildFallback(
        VideoInfo info,
        StreamFormat? video,
        StreamFormat? audio,
        int? maxHeight,
        string? ytDlpPath)
    {
        var pageUrl = YouTubeIds.IsVideoId(info.Id)
            ? "https://www.youtube.com/watch?v=" + info.Id
            : info.WebpageUrl;

        return new YtdlFallbackRequest(pageUrl, FallbackFormat(video, audio, maxHeight), info.Title, ytDlpPath);
    }

    internal static string FallbackFormat(StreamFormat? video, StreamFormat? audio, int? maxHeight)
    {
        var choices = new List<string>();

        if (video is not null && IsSafeFormatId(video.FormatId))
        {
            choices.Add(audio is not null && IsSafeFormatId(audio.FormatId)
                ? $"{video.FormatId}+{audio.FormatId}"
                : $"{video.FormatId}+bestaudio");
        }

        var cap = maxHeight is { } h ? $"[height<=?{h}]" : "";
        choices.Add($"bestvideo{cap}+bestaudio/best{cap}");

        return string.Join("/", choices);
    }

    internal static IReadOnlyList<KeyValuePair<string, string>> MergeHeaders(params StreamFormat?[] formats)
    {
        var merged = new List<KeyValuePair<string, string>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var format in formats)
        {
            if (format?.HttpHeaders is null) continue;

            foreach (var (name, value) in format.HttpHeaders)
            {
                if (SkippedHeaders.Contains(name)) continue;
                if (HasLineBreak(name) || HasLineBreak(value) || name.Contains(':')) continue;
                if (!seen.Add(name)) continue; // first stream (video) wins

                merged.Add(new KeyValuePair<string, string>(name, value));
            }
        }

        return merged;
    }

    private static bool HasLineBreak(string text) => text.Contains('\r') || text.Contains('\n');

    private static bool IsSafeFormatId(string id) => SafeFormatIdRegex().IsMatch(id);

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]+\z")]
    private static partial Regex SafeFormatIdRegex();
}
