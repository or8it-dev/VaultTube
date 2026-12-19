using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

public sealed class YtDlpException : Exception
{
    public YtDlpException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Runs yt-dlp as a child process and parses its JSON output.</summary>
public sealed partial class YtDlpService
{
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

    /// <summary>Accepts a full http(s) URL or a bare 11-character YouTube video ID.</summary>
    public static string NormalizeUrl(string input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0)
            throw new ArgumentException("Enter a YouTube link or video ID.");

        if (VideoIdRegex().IsMatch(text))
            return "https://www.youtube.com/watch?v=" + text;

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return uri.ToString();

        throw new ArgumentException("That doesn't look like a link or a video ID.");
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
                    FormatNote = Str(f, "format_note")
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
            DurationSeconds = Dbl(root, "duration"),
            ThumbnailUrl = Str(root, "thumbnail"),
            UserAgent = userAgent,
            Formats = formats
        };
    }

    private async Task<string> RunAsync(IEnumerable<string> args, CancellationToken ct)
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
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new YtDlpException($"Could not start yt-dlp at '{_executable}': {ex.Message}", ex);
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

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            var message = string.IsNullOrWhiteSpace(stderr) ? $"exit code {process.ExitCode}" : stderr.Trim();
            throw new YtDlpException($"yt-dlp failed: {message}");
        }

        return stdout;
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

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoIdRegex();
}
