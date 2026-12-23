namespace VaultTube.Core.Services;

/// <summary>Where VaultTube keeps its files.</summary>
public static class AppPaths
{
    /// <summary>~/.config/VaultTube on Linux, %APPDATA%\VaultTube on Windows.</summary>
    public static string ConfigDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VaultTube");

    /// <summary>
    /// Where tools VaultTube downloads for itself (yt-dlp, Deno, ffmpeg) live: ~/.local/share/VaultTube/tools
    /// on Linux, %LOCALAPPDATA%\VaultTube\tools on Windows. It survives rebuilding or replacing the app folder.
    /// </summary>
    public static string ToolsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VaultTube", "tools");

    /// <summary>Default download folder: the user's Videos folder plus "VaultTube".</summary>
    public static string DefaultDownloadDir()
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(videos))
            videos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");

        return Path.Combine(videos, "VaultTube");
    }
}
