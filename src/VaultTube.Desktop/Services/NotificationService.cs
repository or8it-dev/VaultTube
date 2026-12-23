using System.Diagnostics;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.Services;

/// <summary>Desktop notifications through notify-send. Only Linux is supported for now.</summary>
internal sealed class NotificationService
{
    private sealed record RunResult(int ExitCode, string Output);

    public bool IsSupported => OperatingSystem.IsLinux();

    /// <summary>
    /// Shows a notification. When <paramref name="onWatch"/> is given the notification gets a "Watch" button;
    /// if notify-send is too old for actions it falls back to a plain notification.
    /// </summary>
    public async Task ShowAsync(string title, string body, Action? onWatch = null)
    {
        if (!IsSupported) return;

        if (onWatch is not null)
        {
            var result = await RunAsync(NotifySend.BuildArguments(title, body, withWatchAction: true));
            if (result is { ExitCode: 0 })
            {
                if (result.Output.Trim() == NotifySend.WatchAction)
                    onWatch();
                return;
            }
        }

        await RunAsync(NotifySend.BuildArguments(title, body, withWatchAction: false));
    }

    private static async Task<RunResult?> RunAsync(IEnumerable<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo("notify-send")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process is null) return null;

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);

            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(); } catch (Exception) { /* already gone */ }
                return null;
            }

            await errorTask;
            return new RunResult(process.ExitCode, await outputTask);
        }
        catch (Exception)
        {
            // notify-send isn't installed, or the notification service isn't running.
            return null;
        }
    }
}
