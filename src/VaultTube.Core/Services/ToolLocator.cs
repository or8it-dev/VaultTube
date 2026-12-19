namespace VaultTube.Core.Services;

/// <summary>Finds external executables (yt-dlp, mpv): explicit path, bundled "tools" folder, then PATH.</summary>
public static class ToolLocator
{
    public static string? Find(string name, string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
            return overridePath;

        var exe = OperatingSystem.IsWindows() ? name + ".exe" : name;

        var bundled = Path.Combine(AppContext.BaseDirectory, "tools", exe);
        if (File.Exists(bundled))
            return bundled;

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        var dirs = pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var dir in dirs)
        {
            var candidate = Path.Combine(dir, exe);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
