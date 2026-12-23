using System.Diagnostics;

namespace VaultTube.Core.Services;

/// <summary>Where a tool was found.</summary>
public enum ToolSource
{
    NotFound,
    Settings,
    Bundled,
    Downloaded,
    Path
}

/// <summary>A tool lookup result for display, such as "yt-dlp: /opt/VaultTube/tools/yt-dlp (bundled)".</summary>
public sealed record ToolInfo(string Name, string? Location, ToolSource Source)
{
    public override string ToString() => Source switch
    {
        ToolSource.NotFound => $"{Name}: not found",
        ToolSource.Settings => $"{Name}: {Location} (from settings)",
        ToolSource.Bundled => $"{Name}: {Location} (bundled)",
        ToolSource.Downloaded => $"{Name}: {Location} (installed by VaultTube)",
        _ => $"{Name}: {Location} (system)"
    };
}

/// <summary>
/// Finds external tools (yt-dlp, mpv, ffmpeg, deno): an explicit path, then the "tools" folder next to the
/// app, then PATH. The tools folder is also put first on PATH for the programs VaultTube starts, so yt-dlp
/// finds a bundled ffmpeg and Deno without any extra setup.
/// </summary>
public static class ToolLocator
{
    /// <summary>The "tools" folder next to the app (it may not exist).</summary>
    public static string ToolsDirectory => Path.Combine(AppContext.BaseDirectory, "tools");

    /// <summary>The per-user folder VaultTube installs tools into (see <see cref="AppPaths.ToolsDir"/>).</summary>
    public static string UserToolsDirectory => AppPaths.ToolsDir;

    public static string? Find(string name, string? overridePath = null) => Describe(name, overridePath).Location;

    public static ToolInfo Describe(string name, string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
            return new ToolInfo(name, overridePath, ToolSource.Settings);

        var exe = ExecutableName(name);

        var bundled = Path.Combine(ToolsDirectory, exe);
        if (File.Exists(bundled))
            return new ToolInfo(name, bundled, ToolSource.Bundled);

        var downloaded = Path.Combine(UserToolsDirectory, exe);
        if (File.Exists(downloaded))
            return new ToolInfo(name, downloaded, ToolSource.Downloaded);

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        var dirs = pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var dir in dirs)
        {
            var candidate = Path.Combine(dir, exe);
            if (File.Exists(candidate))
                return new ToolInfo(name, candidate, ToolSource.Path);
        }

        return new ToolInfo(name, null, ToolSource.NotFound);
    }

    /// <summary>
    /// Makes a program VaultTube starts able to find the bundled tools (ffmpeg, Deno, ...) by putting the
    /// tools folder at the front of its PATH. Does nothing when there is no tools folder.
    /// </summary>
    public static void UseBundledTools(ProcessStartInfo psi)
    {
        var current = psi.Environment.TryGetValue("PATH", out var existing) && existing is not null
            ? existing
            : Environment.GetEnvironmentVariable("PATH") ?? "";

        psi.Environment["PATH"] = WithToolDirectories(current, ToolsDirectory, UserToolsDirectory);
    }

    internal static void UseBundledTools(ProcessStartInfo psi, string toolsDirectory)
    {
        var current = psi.Environment.TryGetValue("PATH", out var existing) && existing is not null
            ? existing
            : Environment.GetEnvironmentVariable("PATH") ?? "";

        psi.Environment["PATH"] = WithToolDirectories(current, toolsDirectory);
    }

    /// <summary>
    /// Puts VaultTube's tool folders (the ones that exist) at the front of this app's own PATH, once. Anything
    /// the app starts, and anything libmpv starts in-process (its yt-dlp hook), then finds the same tools.
    /// Call at startup and again after installing tools.
    /// </summary>
    public static void AddToolsToProcessPath()
    {
        var current = Environment.GetEnvironmentVariable("PATH") ?? "";
        var updated = WithToolDirectories(current, ToolsDirectory, UserToolsDirectory);
        if (updated != current)
            Environment.SetEnvironmentVariable("PATH", updated);
    }

    /// <summary>Returns the PATH with each existing tool folder in front (and not repeated).</summary>
    internal static string WithToolDirectories(string path, params string[] toolDirectories)
    {
        var existing = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        var front = new List<string>();

        foreach (var dir in toolDirectories)
        {
            if (!Directory.Exists(dir)) continue;
            if (existing.Contains(dir) || front.Contains(dir)) continue;
            front.Add(dir);
        }

        return front.Count == 0 ? path : string.Join(Path.PathSeparator, front.Concat(existing));
    }

    private static string ExecutableName(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
}
