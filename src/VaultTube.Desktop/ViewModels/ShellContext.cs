using VaultTube.Core.Models;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>What the downloads and subscriptions view models share with the main one.</summary>
public sealed class ShellContext
{
    public required SettingsService SettingsService { get; init; }
    public required AppSettings Settings { get; init; }

    /// <summary>Shows a message in the status bar. Safe to call from any thread.</summary>
    public required Action<string> SetStatus { get; init; }

    /// <summary>Opens a video's page in the main view. Call on the UI thread.</summary>
    public required Action<string> OpenVideo { get; init; }

    public void SaveSettings() => SettingsService.Save(Settings);

    public string? FindYtDlp() => ToolLocator.Find("yt-dlp", Settings.YtDlpPath);

    /// <summary>Returns a yt-dlp wrapper, or null (after showing a message) when yt-dlp can't be found.</summary>
    public YtDlpService? GetYtDlp()
    {
        var path = FindYtDlp();
        if (path is null)
        {
            SetStatus("yt-dlp was not found. Press \"Install missing tools\" under Settings > Tools, " +
                      "or set YtDlpPath in " + SettingsService.FilePath);
            return null;
        }

        return new YtDlpService(path);
    }
}
