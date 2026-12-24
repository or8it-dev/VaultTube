using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

public sealed class YtDlpException : Exception
{
    /// <summary>The raw yt-dlp output, kept for logs. <see cref="Exception.Message"/> is the friendly version.</summary>
    public string? Details { get; }

    public YtDlpException(string message, string? details = null, Exception? inner = null)
        : base(message, inner)
    {
        Details = details;
    }
}

/// <summary>Runs yt-dlp as a child process and parses its JSON output.</summary>
public sealed class YtDlpService
{
    private sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);

    private readonly string _executable;

    public YtDlpService(string executable)
    {
        _executable = executable;
    }

    public async Task<string> GetVersionAsync(CancellationToken ct = default)
    {
        var output = await RunAsync(["--version"], ct);
        return output.Trim();
    }

    public async Task<VideoInfo> GetVideoInfoAsync(string urlOrId, CancellationToken ct = default)
    {
        var url = NormalizeUrl(urlOrId);

        // "--" ends option parsing so the URL can never be read as a yt-dlp flag.
        var json = await RunAsync(["-J", "--no-playlist", "--no-warnings", "--", url], ct);
        return ParseVideoInfo(json);
    }

    /// <summary>Searches YouTube. Returns flat results (no stream URLs), which is fast.</summary>
    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int count = 20, CancellationToken ct = default)
    {
        var text = (query ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (text.Length == 0)
            throw new ArgumentException("Enter something to search for.");

        count = Math.Clamp(count, 1, 100);

        var json = await RunAsync(["-J", "--flat-playlist", "--no-warnings", "--", $"ytsearch{count}:{text}"], ct);
        return ParseSearchResults(json);
    }

    /// <summary>
    /// Looks up a channel (ID and name) from a handle or channel URL that
    /// <see cref="ChannelInput.Parse"/> produced. Only the first video entry is listed, so this is quick.
    /// </summary>
    public async Task<ChannelInfo> GetChannelAsync(string resolveUrl, CancellationToken ct = default)
    {
        var json = await RunAsync(["-J", "--flat-playlist", "--playlist-items", "1", "--no-warnings", "--", resolveUrl], ct);
        return ParseChannelInfo(json)
               ?? throw new YtDlpException("Couldn't find a channel at that address.");
    }

    /// <summary>
    /// Lists a channel's newest uploads through yt-dlp. Used when the public feed can't be read.
    /// Flat listings carry no upload dates, so entries come back newest first with no date.
    /// </summary>
    public async Task<IReadOnlyList<FeedEntry>> GetChannelVideosAsync(string channelId, int count = 15, CancellationToken ct = default)
    {
        if (!YouTubeIds.IsChannelId(channelId))
            throw new ArgumentException("Not a valid channel ID.", nameof(channelId));

        count = Math.Clamp(count, 1, 50);
        var url = "https://www.youtube.com/channel/" + channelId + "/videos";
        var json = await RunAsync(["-J", "--flat-playlist", "--playlist-end", count.ToString(), "--no-warnings", "--", url], ct);
        return ParseChannelVideos(json, channelId);
    }

    /// <summary>A channel's page: its name, description, follower count and newest uploads (up to 100, newest first).</summary>
    public async Task<ChannelPage> GetChannelPageAsync(string channelId, int count = 30, CancellationToken ct = default)
    {
        if (!YouTubeIds.IsChannelId(channelId))
            throw new ArgumentException("Not a valid channel ID.", nameof(channelId));

        count = Math.Clamp(count, 1, 100);
        var url = "https://www.youtube.com/channel/" + channelId + "/videos";
        var json = await RunAsync(["-J", "--flat-playlist", "--playlist-end", count.ToString(), "--no-warnings", "--", url], ct);
        return ParseChannelPage(json, channelId);
    }

    internal static ChannelPage ParseChannelPage(string json, string channelId)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var name = Str(root, "channel") ?? Str(root, "uploader") ?? Str(root, "title") ?? channelId;
        if (name.EndsWith(" - Videos", StringComparison.Ordinal)) name = name[..^9];

        var videos = ParseSearchResults(json)
            .Select(v => v with { ChannelId = channelId, Channel = v.Channel ?? name })
            .ToList();

        return new ChannelPage(channelId, name, Str(root, "description"), Lng(root, "channel_follower_count"), videos);
    }

    internal static IReadOnlyList<FeedEntry> ParseChannelVideos(string json, string channelId)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var channelName = Str(root, "channel") ?? Str(root, "uploader");
        var list = new List<FeedEntry>();

        if (!root.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var e in entries.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            var id = Str(e, "id");
            if (!YouTubeIds.IsVideoId(id)) continue;

            list.Add(new FeedEntry
            {
                VideoId = id!,
                Title = Str(e, "title") ?? "(untitled)",
                ChannelId = channelId,
                ChannelName = Str(e, "channel") ?? Str(e, "uploader") ?? channelName,
                Published = null
            });
        }

        return list;
    }

    /// <summary>
    /// Runs "yt-dlp -U" and returns what it printed. Package-manager installs (dnf, pip) can't
    /// self-update; in that case the output says so and is returned as-is.
    /// </summary>
    public async Task<string> UpdateAsync(CancellationToken ct = default)
    {
        var result = await RunProcessAsync(["-U"], ct);

        var lines = (result.Stdout + "\n" + result.Stderr)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .TakeLast(3);

        var text = string.Join(" ", lines);
        return text.Length == 0 ? "yt-dlp finished without any output." : text;
    }

    /// <summary>Accepts a full http(s) URL or a bare 11-character YouTube video ID.</summary>
    public static string NormalizeUrl(string input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0)
            throw new ArgumentException("Enter a YouTube link or video ID.");

        if (YouTubeIds.IsVideoId(text))
            return "https://www.youtube.com/watch?v=" + text;

        if (IsHttpUrl(text, out var uri))
            return uri.ToString();

        throw new ArgumentException("That doesn't look like a link or a video ID.");
    }

    /// <summary>True when search-box text should be opened directly instead of searched for.</summary>
    public static bool LooksLikeUrlOrId(string input)
    {
        var text = (input ?? "").Trim();
        return YouTubeIds.IsLikelyBareId(text) || IsHttpUrl(text, out _);
    }

    internal static VideoInfo ParseVideoInfo(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var formats = new List<StreamFormat>();
        if (root.TryGetProperty("formats", out var formatsEl) && formatsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in formatsEl.EnumerateArray())
            {
                var id = Str(f, "format_id");
                if (id is null) continue;

                formats.Add(new StreamFormat
                {
                    FormatId = id,
                    Url = Str(f, "url"),
                    Ext = Str(f, "ext"),
                    Protocol = Str(f, "protocol"),
                    VCodec = Str(f, "vcodec"),
                    ACodec = Str(f, "acodec"),
                    Width = Int(f, "width"),
                    Height = Int(f, "height"),
                    Fps = Dbl(f, "fps"),
                    Tbr = Dbl(f, "tbr"),
                    FormatNote = Str(f, "format_note"),
                    Language = Str(f, "language"),
                    HttpHeaders = Headers(f)
                });
            }
        }

        string? userAgent = null;
        if (root.TryGetProperty("http_headers", out var headers) && headers.ValueKind == JsonValueKind.Object)
            userAgent = Str(headers, "User-Agent");

        return new VideoInfo
        {
            Id = Str(root, "id") ?? "",
            Title = Str(root, "title") ?? "(untitled)",
            WebpageUrl = Str(root, "webpage_url") ?? "",
            Channel = Str(root, "channel") ?? Str(root, "uploader"),
            ChannelId = Str(root, "channel_id"),
            Description = Str(root, "description"),
            DurationSeconds = Dbl(root, "duration"),
            ThumbnailUrl = Str(root, "thumbnail"),
            UserAgent = userAgent,
            Chapters = ParseChapters(root),
            Formats = formats
        };
    }

    internal static IReadOnlyList<VideoChapter> ParseChapters(JsonElement root)
    {
        var chapters = new List<VideoChapter>();
        if (!root.TryGetProperty("chapters", out var el) || el.ValueKind != JsonValueKind.Array) return chapters;

        foreach (var c in el.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            var start = Dbl(c, "start_time");
            var end = Dbl(c, "end_time");
            if (start is null || end is null || start < 0 || end <= start) continue;

            var title = (Str(c, "title") ?? "").Trim();
            chapters.Add(new VideoChapter(start.Value, end.Value, title.Length == 0 ? "Chapter " + (chapters.Count + 1) : title));
        }

        return chapters;
    }

    internal static ChannelInfo? ParseChannelInfo(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var id = Str(root, "channel_id");
        if (!YouTubeIds.IsChannelId(id)) return null;

        var name = Str(root, "channel") ?? Str(root, "uploader") ?? Str(root, "title") ?? id!;
        return new ChannelInfo(id!, name);
    }

    internal static IReadOnlyList<SearchResult> ParseSearchResults(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var results = new List<SearchResult>();

        if (!doc.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return results;

        foreach (var e in entries.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;

            // Skips channels, playlists and anything else that isn't a plain video ID.
            var id = Str(e, "id");
            if (!YouTubeIds.IsVideoId(id)) continue;

            results.Add(new SearchResult
            {
                Id = id!,
                Title = Str(e, "title") ?? "(untitled)",
                Channel = Str(e, "channel") ?? Str(e, "uploader"),
                ChannelId = YouTubeIds.IsChannelId(Str(e, "channel_id")) ? Str(e, "channel_id") : null,
                DurationSeconds = Dbl(e, "duration"),
                ViewCount = Lng(e, "view_count")
            });
        }

        return results;
    }

    private async Task<string> RunAsync(IEnumerable<string> args, CancellationToken ct)
    {
        var result = await RunProcessAsync(args, ct);
        if (result.ExitCode != 0)
            throw new YtDlpException(YtDlpErrorExplainer.Explain(result.Stderr), result.Stderr);

        return result.Stdout;
    }

    private async Task<ProcessResult> RunProcessAsync(IEnumerable<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(_executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        ToolLocator.UseBundledTools(psi);
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new YtDlpException($"Could not start yt-dlp at '{_executable}': {ex.Message}", null, ex);
        }

        // Read both streams concurrently so neither pipe can fill up and deadlock the process.
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return new ProcessResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // Process already gone.
        }
    }

    private static bool IsHttpUrl(string text, out Uri uri)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out var parsed) &&
            (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private static Dictionary<string, string>? Headers(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object ||
            !el.TryGetProperty("http_headers", out var headers) ||
            headers.ValueKind != JsonValueKind.Object)
            return null;

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in headers.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { } value)
                result[property.Name] = value;
        }

        return result.Count == 0 ? null : result;
    }

    private static string? Str(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var p)) return null;
        return p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    }

    private static double? Dbl(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var p)) return null;
        return p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var d) ? d : null;
    }

    private static int? Int(JsonElement el, string name)
    {
        var d = Dbl(el, name);
        return d is null ? null : (int)Math.Round(d.Value);
    }

    private static long? Lng(JsonElement el, string name)
    {
        var d = Dbl(el, name);
        return d is null ? null : (long)Math.Round(d.Value);
    }
}
