using System.Diagnostics;

namespace VaultTube.Core.Services;

/// <summary>What installing mpv through the system's package manager would run.</summary>
public sealed record SystemInstallPlan(string Manager, IReadOnlyList<string> Command)
{
    /// <summary>The command as it would be typed, for showing to the user.</summary>
    public string Display => string.Join(' ', Command);
}

/// <summary>
/// mpv and libmpv come from the system's package manager: they depend on many system libraries, so they can't
/// be copied in like yt-dlp. This asks the desktop for permission (pkexec) and runs the one fixed command.
/// </summary>
public static class SystemPackages
{
    public static SystemInstallPlan? PlanForMpv() => PlanForMpv(OperatingSystem.IsLinux(), Exists);

    internal static SystemInstallPlan? PlanForMpv(bool linux, Func<string, bool> commandExists)
    {
        if (!linux || !commandExists("pkexec")) return null;

        if (commandExists("dnf"))
            return new SystemInstallPlan("dnf", ["pkexec", "dnf", "install", "-y", "mpv", "mpv-libs"]);
        if (commandExists("apt-get"))
            return new SystemInstallPlan("apt", ["pkexec", "apt-get", "install", "-y", "mpv", "libmpv2"]);
        if (commandExists("pacman"))
            return new SystemInstallPlan("pacman", ["pkexec", "pacman", "-S", "--noconfirm", "mpv"]);
        if (commandExists("zypper"))
            return new SystemInstallPlan("zypper", ["pkexec", "zypper", "--non-interactive", "install", "mpv", "libmpv2"]);

        return null;
    }

    /// <summary>Runs the plan. Returns whether it succeeded and the last lines of what it printed.</summary>
    public static async Task<(bool Success, string Output)> RunAsync(SystemInstallPlan plan, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(plan.Command[0])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in plan.Command.Skip(1))
            psi.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(psi);
            if (process is null) return (false, "The installer couldn't be started.");

            var output = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);

            var text = (await output + "\n" + await error).Trim();
            var tail = string.Join('\n', text.Split('\n').TakeLast(6));

            // pkexec exits with 126 or 127 when the password prompt is dismissed or not allowed.
            return process.ExitCode switch
            {
                0 => (true, tail),
                126 or 127 => (false, "The password prompt was cancelled, or this account isn't allowed to install software."),
                _ => (false, tail)
            };
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static bool Exists(string command)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir, command)));
    }
}
