using System.Diagnostics;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>Plays two direct stream URLs (video + optional separate audio).</summary>
public sealed record PlaybackRequest(
    string VideoUrl,
    string? AudioUrl,
    string Title,
    string? UserAgent,
    IReadOnlyList<KeyValuePair<string, string>>? Headers = null,
    double? StartSeconds = null);

/// <summary>Lets mpv's own yt-dlp integration resolve and open the page URL (used when direct streams are rejected).</summary>
public sealed record YtdlFallbackRequest(
    string PageUrl,
    string Format,
    string Title,
    string? YtDlpPath,
    double? StartSeconds = null);

public enum PlaybackOutcome
{
    /// <summary>mpv exited normally (the video ended or the window was closed).</summary>
    Finished,

    /// <summary>VaultTube stopped mpv (Stop button, new video, or app exit).</summary>
    Stopped,

    /// <summary>mpv could not open the stream (for example HTTP 403). Worth retrying another way.</summary>
    LoadFailed,

    /// <summary>mpv exited with some other error.</summary>
    Failed
}

public sealed record PlaybackResult(PlaybackOutcome Outcome, int ExitCode);

/// <summary>
/// Phase 1 player: launches mpv in its own window with separate video and audio streams.
/// Embedding libmpv inside the Avalonia window comes later.
/// </summary>
public sealed class MpvPlayerService
{
    private sealed class Run
    {
        public required Process Process { get; init; }
        public volatile bool StopRequested;
    }

    private readonly string _executable;
    private Run? _current;

    public MpvPlayerService(string executable)
    {
        _executable = executable;
    }

    public bool IsRunning => _current is { Process: { HasExited: false } };

    /// <summary>Starts playback of direct streams and completes when the mpv window is closed.</summary>
    public Task<PlaybackResult> PlayAsync(PlaybackRequest request, SmoothnessMode smoothness, CancellationToken ct = default,
        Action<MpvProgress>? onProgress = null, MpvWindowStyle style = MpvWindowStyle.Plain) =>
        RunAsync(BuildArguments(request, smoothness, style), onProgress, ct);

    /// <summary>Starts playback through mpv's yt-dlp hook and completes when the mpv window is closed.</summary>
    public Task<PlaybackResult> PlayFallbackAsync(YtdlFallbackRequest request, SmoothnessMode smoothness, CancellationToken ct = default,
        Action<MpvProgress>? onProgress = null, MpvWindowStyle style = MpvWindowStyle.Plain) =>
        RunAsync(BuildFallbackArguments(request, smoothness, style), onProgress, ct);

    public void Stop()
    {
        var run = _current;
        if (run is null) return;

        try
        {
            if (!run.Process.HasExited)
            {
                run.StopRequested = true;
                run.Process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // Already exited.
        }
    }

    private async Task<PlaybackResult> RunAsync(IReadOnlyList<string> args, Action<MpvProgress>? onProgress, CancellationToken ct)
    {
        Stop();

        var psi = new ProcessStartInfo(_executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = onProgress is not null,
            RedirectStandardError = onProgress is not null
        };

        ToolLocator.UseBundledTools(psi);

        // The status line is how VaultTube learns the playback position (for resume).
        var final = new List<string>(args);
        if (onProgress is not null)
        {
            var separator = final.IndexOf("--");
            final.Insert(separator < 0 ? final.Count : separator, "--term-status-msg=" + MpvProgress.StatusTemplate);
        }

        foreach (var arg in final)
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.Start();

        var run = new Run { Process = process };
        _current = run;

        var reader = onProgress is null
            ? Task.CompletedTask
            : Task.WhenAll(
                // Blocking reads get their own threads: on a busy machine the shared thread pool can start them late,
                // and then output that arrived seconds apart is read back to back and wrongly throttled.
                Task.Factory.StartNew(() => ReadProgress(process.StandardOutput, onProgress), CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default),
                Task.Factory.StartNew(() => ReadProgress(process.StandardError, onProgress), CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default));

        try
        {
            await process.WaitForExitAsync(ct);
            await reader;
        }
        catch (OperationCanceledException)
        {
            Stop();
            throw;
        }
        finally
        {
            if (ReferenceEquals(_current, run)) _current = null;
        }

        return Classify(process.ExitCode, run.StopRequested);
    }

    /// <summary>
    /// Reads mpv's output, which uses carriage returns to redraw one status line, and reports the position
    /// at most every two seconds. Other lines are passed on to the terminal.
    /// </summary>
    private static void ReadProgress(StreamReader reader, Action<MpvProgress> onProgress)
    {
        try
        {
            var line = new System.Text.StringBuilder();
            var last = DateTime.MinValue;
            int c;

            while ((c = reader.Read()) >= 0)
            {
                if (c != '\r' && c != '\n')
                {
                    if (line.Length < 200) line.Append((char)c);
                    continue;
                }

                var text = line.ToString();
                line.Clear();

                if (text.StartsWith("VTPOS", StringComparison.Ordinal))
                {
                    if (DateTime.UtcNow - last < TimeSpan.FromSeconds(2)) continue;
                    if (MpvProgress.TryParse(text, out var progress))
                    {
                        last = DateTime.UtcNow;
                        onProgress(progress);
                    }
                }
                else if (text.Length > 0)
                {
                    // Keep mpv's own messages visible in the terminal, as before.
                    Console.Error.WriteLine(text);
                }
            }
        }
        catch (Exception)
        {
            // mpv closed its output; nothing more to read.
        }
    }

    /// <summary>mpv exit codes: 0 normal, 1 initialisation error, 2 file could not be played, 3 some files could not be played.</summary>
    internal static PlaybackResult Classify(int exitCode, bool stopRequested)
    {
        if (stopRequested) return new PlaybackResult(PlaybackOutcome.Stopped, exitCode);

        return exitCode switch
        {
            0 => new PlaybackResult(PlaybackOutcome.Finished, exitCode),
            2 or 3 => new PlaybackResult(PlaybackOutcome.LoadFailed, exitCode),
            _ => new PlaybackResult(PlaybackOutcome.Failed, exitCode)
        };
    }

    public static IReadOnlyList<string> BuildArguments(PlaybackRequest request, SmoothnessMode smoothness, MpvWindowStyle style = MpvWindowStyle.Plain)
    {
        var args = CommonArguments(request.Title, smoothness);
        args.Add("--ytdl=no"); // we already resolved the streams with yt-dlp
        AddStart(args, request.StartSeconds);

        if (!string.IsNullOrWhiteSpace(request.UserAgent))
            args.Add($"--user-agent={request.UserAgent}");

        if (request.Headers is not null)
        {
            // -append adds one list item without splitting on commas, so header values stay intact.
            foreach (var header in request.Headers)
                args.Add($"--http-header-fields-append={header.Key}: {header.Value}");
        }

        if (!string.IsNullOrWhiteSpace(request.AudioUrl))
            args.Add($"--audio-file={request.AudioUrl}");

        AddStyle(args, request.Title, style);
        args.Add("--");
        args.Add(request.VideoUrl);
        return args;
    }

    public static IReadOnlyList<string> BuildFallbackArguments(YtdlFallbackRequest request, SmoothnessMode smoothness, MpvWindowStyle style = MpvWindowStyle.Plain)
    {
        var args = CommonArguments(request.Title, smoothness);
        args.Add("--ytdl=yes");
        AddStart(args, request.StartSeconds);
        args.Add($"--ytdl-format={request.Format}");

        // script-opts is a comma-separated key=value list, so a path containing "," or "=" can't be passed safely.
        if (!string.IsNullOrWhiteSpace(request.YtDlpPath) &&
            request.YtDlpPath.IndexOfAny([',', '=']) < 0 &&
            Path.IsPathRooted(request.YtDlpPath))
        {
            args.Add($"--script-opts=ytdl_hook-ytdl_path={request.YtDlpPath}");
        }

        AddStyle(args, request.Title, style);
        args.Add("--");
        args.Add(request.PageUrl);
        return args;
    }

    /// <summary>
    /// The "VaultTube" look for the separate mpv window. Only long-standing mpv options are used, because an
    /// option an older mpv doesn't know makes it refuse to start. Added last so it can't be overridden by
    /// (or override) the streaming options above.
    /// </summary>
    internal static void AddStyle(List<string> args, string title, MpvWindowStyle style)
    {
        if (style != MpvWindowStyle.VaultTube) return;

        var clean = new string(title.Where(c => !char.IsControl(c)).ToArray());
        if (clean.Length > 0)
            args.Add("--force-media-title=" + clean);

        args.Add("--osd-playing-msg=${media-title}");
        args.Add("--osd-playing-msg-duration=3000");
        args.Add("--osd-font-size=34");
        args.Add("--osd-border-size=2.5");
        args.Add("--osd-duration=1800");
        args.Add("--osd-on-seek=msg-bar");
        args.Add("--cursor-autohide=1500");
        args.Add("--autofit=70%x70%");
        args.Add("--autofit-larger=92%x92%");
        args.Add("--demuxer-max-bytes=400MiB");
        args.Add("--demuxer-readahead-secs=60");
        args.Add("--script-opts-append=osc-hidetimeout=2000");
        args.Add("--script-opts-append=osc-seekbarstyle=bar");
        args.Add("--script-opts-append=osc-boxalpha=140");
    }

    private static void AddStart(List<string> args, double? startSeconds)
    {
        if (startSeconds is > 0 and < 10_000_000)
            args.Add("--start=" + startSeconds.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
    }

    private static List<string> CommonArguments(string title, SmoothnessMode smoothness)
    {
        var args = new List<string>
        {
            "--force-window=yes",
            "--hwdec=auto-safe",
            $"--title=VaultTube - {title}"
        };

        if (smoothness != SmoothnessMode.Off)
        {
            // Motion (true frame generation) is not implemented yet and falls back to this.
            args.Add("--video-sync=display-resample");
            args.Add("--interpolation=yes");
            args.Add("--tscale=oversample");
        }

        return args;
    }
}
