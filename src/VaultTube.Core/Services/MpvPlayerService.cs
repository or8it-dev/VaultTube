using System.Diagnostics;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

public sealed record PlaybackRequest(
    string VideoUrl,
    string? AudioUrl,
    string Title,
    string? UserAgent);

/// <summary>
/// Phase 1 player: launches mpv in its own window with separate video and audio streams.
/// Embedding libmpv inside the Avalonia window comes in Phase 2.
/// </summary>
public sealed class MpvPlayerService
{
    private readonly string _executable;
    private Process? _process;

    public MpvPlayerService(string executable)
    {
        _executable = executable;
    }

    public bool IsRunning => _process is { HasExited: false };

    /// <summary>Starts playback and completes when the mpv window is closed.</summary>
    public async Task PlayAsync(PlaybackRequest request, SmoothnessMode smoothness, CancellationToken ct = default)
    {
        Stop();

        var psi = new ProcessStartInfo(_executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in BuildArguments(request, smoothness))
            psi.ArgumentList.Add(arg);

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.Start();
        _process = process;

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            Stop();
            throw;
        }
    }

    public void Stop()
    {
        try
        {
            if (_process is { HasExited: false } p)
                p.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // Already exited.
        }
    }

    public static IReadOnlyList<string> BuildArguments(PlaybackRequest request, SmoothnessMode smoothness)
    {
        var args = new List<string>
        {
            "--force-window=yes",
            "--hwdec=auto-safe",
            "--ytdl=no", // we already resolved the streams with yt-dlp
            $"--title=VaultTube - {request.Title}"
        };

        if (!string.IsNullOrWhiteSpace(request.UserAgent))
            args.Add($"--user-agent={request.UserAgent}");

        if (!string.IsNullOrWhiteSpace(request.AudioUrl))
            args.Add($"--audio-file={request.AudioUrl}");

        if (smoothness != SmoothnessMode.Off)
        {
            // Motion (true frame generation) is not implemented yet and falls back to this.
            args.Add("--video-sync=display-resample");
            args.Add("--interpolation=yes");
            args.Add("--tscale=oversample");
        }

        args.Add("--");
        args.Add(request.VideoUrl);
        return args;
    }
}
