using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

public enum DownloadState
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled
}

public sealed class DownloadJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public required string Url { get; init; }
    public required string Title { get; init; }
    public required DownloadOptions Options { get; init; }

    public DownloadState State { get; internal set; } = DownloadState.Queued;

    /// <summary>Progress of the current part (YouTube downloads video and audio as separate parts).</summary>
    public double Percent { get; internal set; }

    /// <summary>1 for the first file yt-dlp downloads, 2 for the second, and so on.</summary>
    public int Part { get; internal set; }

    public string? Speed { get; internal set; }
    public string? Eta { get; internal set; }
    public string? FilePath { get; internal set; }
    public string? Error { get; internal set; }

    internal CancellationTokenSource Cancellation { get; } = new();

    public bool IsFinished => State is DownloadState.Completed or DownloadState.Failed or DownloadState.Cancelled;

    /// <summary>Queued to Running. Returns false if the job was cancelled while waiting.</summary>
    internal bool TryStart()
    {
        lock (this)
        {
            if (State != DownloadState.Queued) return false;
            State = DownloadState.Running;
            return true;
        }
    }

    /// <summary>Marks a still-queued job as cancelled. Returns false if it already started.</summary>
    internal bool TryCancelQueued()
    {
        lock (this)
        {
            if (State != DownloadState.Queued) return false;
            State = DownloadState.Cancelled;
            return true;
        }
    }
}

/// <summary>Runs downloads one at a time through yt-dlp.</summary>
public sealed class DownloadQueue : IDisposable
{
    private readonly string _ytDlp;
    private readonly Channel<DownloadJob> _pending = Channel.CreateUnbounded<DownloadJob>();
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>Raised on a background thread whenever a job changes. Marshal to the UI thread before touching UI.</summary>
    public event Action<DownloadJob>? JobChanged;

    public DownloadQueue(string ytDlpPath)
    {
        _ytDlp = ytDlpPath;
        _ = Task.Run(WorkerAsync);
    }

    public DownloadJob Enqueue(string urlOrId, string title, DownloadOptions options)
    {
        var url = YtDlpService.NormalizeUrl(urlOrId);

        var job = new DownloadJob { Url = url, Title = title, Options = options };
        _pending.Writer.TryWrite(job);
        Raise(job);
        return job;
    }

    public void Cancel(DownloadJob job)
    {
        job.Cancellation.Cancel();

        // A job that hasn't started has no process to kill, so it is marked here and skipped by the worker.
        if (job.TryCancelQueued())
            Raise(job);
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        _pending.Writer.TryComplete();
    }

    private async Task WorkerAsync()
    {
        try
        {
            await foreach (var job in _pending.Reader.ReadAllAsync(_shutdown.Token))
            {
                if (!job.TryStart()) continue;

                Raise(job);
                await RunJobAsync(job);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task RunJobAsync(DownloadJob job)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(job.Cancellation.Token, _shutdown.Token);
        var ct = linked.Token;

        try
        {
            Directory.CreateDirectory(job.Options.OutputDir);

            var psi = new ProcessStartInfo(_ytDlp)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            ToolLocator.UseBundledTools(psi);
            foreach (var arg in DownloadArguments.Build(job.Url, job.Options))
                psi.ArgumentList.Add(arg);

            using var process = new Process { StartInfo = psi };
            process.Start();

            using var killOnCancel = ct.Register(() => TryKill(process));
            var stderrTask = process.StandardError.ReadToEndAsync(ct);

            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync(ct)) is not null)
            {
                if (DownloadProgressParser.Parse(line) is { } progress)
                {
                    Apply(job, progress);
                    Raise(job);
                }
            }

            await process.WaitForExitAsync(ct);
            var stderr = await stderrTask;

            if (process.ExitCode == 0)
            {
                job.Percent = 100;
                job.Speed = null;
                job.Eta = null;
                job.State = DownloadState.Completed;
            }
            else
            {
                job.Error = YtDlpErrorExplainer.Explain(stderr);
                job.State = DownloadState.Failed;
            }
        }
        catch (OperationCanceledException)
        {
            job.State = DownloadState.Cancelled;
        }
        catch (Win32Exception ex)
        {
            job.Error = $"Could not start yt-dlp at '{_ytDlp}': {ex.Message}";
            job.State = DownloadState.Failed;
        }
        catch (Exception ex)
        {
            job.Error = ex.Message;
            job.State = DownloadState.Failed;
        }

        Raise(job);
    }

    internal static void Apply(DownloadJob job, DownloadProgress progress)
    {
        if (progress.Destination is not null)
        {
            job.Part++;
            job.Percent = 0;
            job.FilePath = progress.Destination;
        }

        if (progress.FinalFile is not null)
            job.FilePath = progress.FinalFile;

        if (progress.Percent is { } percent)
            job.Percent = percent;

        if (progress.Speed is not null) job.Speed = progress.Speed;
        if (progress.Eta is not null) job.Eta = progress.Eta;
    }

    private void Raise(DownloadJob job)
    {
        try
        {
            JobChanged?.Invoke(job);
        }
        catch (Exception)
        {
            // A faulty subscriber must never stop the download worker.
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // Already gone.
        }
    }
}
