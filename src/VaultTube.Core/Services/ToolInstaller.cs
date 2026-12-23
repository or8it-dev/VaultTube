using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace VaultTube.Core.Services;

/// <summary>The tools VaultTube can download for itself.</summary>
public enum ManagedTool
{
    YtDlp,
    Deno,
    Ffmpeg
}

public enum ArchiveKind
{
    /// <summary>The download is the program itself.</summary>
    None,
    Zip,
    TarXz
}

/// <summary>Where to get one tool for one platform, and what to take out of it.</summary>
public sealed record ToolPlan(
    ManagedTool Tool,
    string DisplayName,
    Uri Download,
    Uri Checksums,
    ArchiveKind Kind,
    IReadOnlyList<string> Programs,
    string ApproximateSize)
{
    /// <summary>The file name the download has, which is also the name its checksum is listed under.</summary>
    public string ArchiveName => Path.GetFileName(Download.AbsolutePath);

    /// <summary>The flag that makes the program print its version.</summary>
    public string VersionFlag => Tool == ManagedTool.Ffmpeg ? "-version" : "--version";
}

/// <summary>The download locations. All are official GitHub release assets of the tools' own projects.</summary>
public static class ToolCatalog
{
    public static ToolPlan? PlanFor(ManagedTool tool, bool windows, Architecture architecture)
    {
        var x64 = architecture == Architecture.X64;
        var arm64 = architecture == Architecture.Arm64;
        if (!x64 && !(arm64 && !windows)) return null;

        switch (tool)
        {
            case ManagedTool.YtDlp:
            {
                var name = windows ? "yt-dlp.exe" : x64 ? "yt-dlp_linux" : "yt-dlp_linux_aarch64";
                const string baseUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
                return new ToolPlan(tool, "yt-dlp", new Uri(baseUrl + name), new Uri(baseUrl + "SHA2-256SUMS"),
                    ArchiveKind.None, [windows ? "yt-dlp.exe" : "yt-dlp"], "about 35 MB");
            }

            case ManagedTool.Deno:
            {
                var name = windows ? "deno-x86_64-pc-windows-msvc.zip"
                    : x64 ? "deno-x86_64-unknown-linux-gnu.zip" : "deno-aarch64-unknown-linux-gnu.zip";
                const string baseUrl = "https://github.com/denoland/deno/releases/latest/download/";
                return new ToolPlan(tool, "Deno", new Uri(baseUrl + name), new Uri(baseUrl + name + ".sha256sum"),
                    ArchiveKind.Zip, [windows ? "deno.exe" : "deno"], "about 40 MB");
            }

            case ManagedTool.Ffmpeg:
            {
                var name = windows ? "ffmpeg-master-latest-win64-gpl.zip"
                    : x64 ? "ffmpeg-master-latest-linux64-gpl.tar.xz" : "ffmpeg-master-latest-linuxarm64-gpl.tar.xz";
                const string baseUrl = "https://github.com/yt-dlp/FFmpeg-Builds/releases/latest/download/";
                return new ToolPlan(tool, "ffmpeg", new Uri(baseUrl + name), new Uri(baseUrl + "checksums.sha256"),
                    windows ? ArchiveKind.Zip : ArchiveKind.TarXz,
                    windows ? ["ffmpeg.exe", "ffprobe.exe"] : ["ffmpeg", "ffprobe"], "about 130 MB");
            }

            default:
                return null;
        }
    }

    public static ToolPlan? PlanFor(ManagedTool tool) =>
        PlanFor(tool, OperatingSystem.IsWindows(), RuntimeInformation.OSArchitecture);
}

public sealed class ToolInstallException : Exception
{
    public ToolInstallException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Downloads yt-dlp, Deno and ffmpeg into VaultTube's own tools folder, so nothing has to be installed on the
/// system. Every download is checked against the checksum its project publishes, and the program is run once
/// (to print its version) before it replaces anything.
/// </summary>
public sealed class ToolInstaller
{
    private readonly HttpClient _http;
    private readonly string _toolsDir;

    public ToolInstaller(HttpClient http, string? toolsDir = null)
    {
        _http = http;
        _toolsDir = toolsDir ?? AppPaths.ToolsDir;
    }

    public string ToolsDirectory => _toolsDir;

    public static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VaultTube-tool-installer");
        return http;
    }

    /// <summary>True when every program of the plan is in the tools folder.</summary>
    public bool IsInstalled(ToolPlan plan) =>
        plan.Programs.All(p => File.Exists(Path.Combine(_toolsDir, p)));

    public async Task InstallAsync(ToolPlan plan, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_toolsDir);
        var work = Path.Combine(_toolsDir, ".download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);

        try
        {
            progress?.Report($"Checking the {plan.DisplayName} checksum...");
            var expected = await GetExpectedChecksumAsync(plan, ct);

            var archive = Path.Combine(work, "download");
            await DownloadAsync(plan, archive, progress, ct);

            progress?.Report($"Verifying {plan.DisplayName}...");
            var actual = await Sha256Async(archive, ct);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new ToolInstallException(
                    $"The {plan.DisplayName} download didn't match its published checksum, so it was thrown away. Try again.");

            var staged = new List<(string Temp, string Final)>();
            var extractDir = Path.Combine(work, "extracted");
            Directory.CreateDirectory(extractDir);

            switch (plan.Kind)
            {
                case ArchiveKind.None:
                    staged.Add((archive, plan.Programs[0]));
                    break;

                case ArchiveKind.Zip:
                    foreach (var program in plan.Programs)
                    {
                        var target = Path.Combine(extractDir, program);
                        ExtractFromZip(archive, program, plan.Tool == ManagedTool.Ffmpeg, target);
                        staged.Add((target, program));
                    }
                    break;

                case ArchiveKind.TarXz:
                    progress?.Report($"Unpacking {plan.DisplayName}...");
                    await ExtractTarXzAsync(archive, extractDir, ct);
                    foreach (var program in plan.Programs)
                        staged.Add((FindProgram(extractDir, program), program));
                    break;
            }

            // Prove each program starts before anything is replaced.
            foreach (var (temp, final) in staged)
            {
                MakeExecutable(temp);
                if (final == plan.Programs[0])
                {
                    progress?.Report($"Testing {plan.DisplayName}...");
                    await RunVersionAsync(temp, plan.VersionFlag, plan.DisplayName, ct);
                }
            }

            foreach (var (temp, final) in staged)
                File.Move(temp, Path.Combine(_toolsDir, final), overwrite: true);

            progress?.Report($"{plan.DisplayName} is installed.");
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (Exception) { /* leftovers are harmless */ }
        }
    }

    // ---------------------------------------------------------------- downloading and checking

    private async Task<string> GetExpectedChecksumAsync(ToolPlan plan, CancellationToken ct)
    {
        string text;
        try
        {
            text = await _http.GetStringAsync(plan.Checksums, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new ToolInstallException($"Couldn't download the {plan.DisplayName} checksum ({ex.Message}). Check your internet connection.", ex);
        }

        return ParseChecksum(text, plan.ArchiveName)
               ?? throw new ToolInstallException($"The published checksums have no entry for {plan.ArchiveName}.");
    }

    /// <summary>
    /// Finds the SHA-256 for a file in a checksums file ("hash  name" lines, as sha256sum prints them). A file
    /// holding a single line (a bare hash, or a hash and any name) is taken to be for the one download.
    /// </summary>
    public static string? ParseChecksum(string text, string fileName)
    {
        var hex = new Regex("^[0-9a-fA-F]{64}$");
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var line in lines)
        {
            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !hex.IsMatch(parts[0])) continue;

            var name = parts[1].TrimStart('*', ' ').Trim();
            if (string.Equals(Path.GetFileName(name), fileName, StringComparison.Ordinal))
                return parts[0].ToLowerInvariant();
        }

        // A checksum file for one download holds a single line: either just the hash, or the hash and a name.
        if (lines.Length == 1)
        {
            var first = lines[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
            if (hex.IsMatch(first)) return first.ToLowerInvariant();
        }

        return null;
    }

    private async Task DownloadAsync(ToolPlan plan, string destination, IProgress<string>? progress, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(plan.Download, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using var target = File.Create(destination);

            var buffer = new byte[128 * 1024];
            long done = 0;
            var lastReport = DateTime.MinValue;
            int read;

            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;

                if (DateTime.UtcNow - lastReport > TimeSpan.FromMilliseconds(400))
                {
                    lastReport = DateTime.UtcNow;
                    progress?.Report(total is > 0
                        ? $"Downloading {plan.DisplayName}: {done / 1_000_000} of {total.Value / 1_000_000} MB"
                        : $"Downloading {plan.DisplayName}: {done / 1_000_000} MB");
                }
            }
        }
        catch (HttpRequestException ex)
        {
            throw new ToolInstallException($"Couldn't download {plan.DisplayName} ({ex.Message}). Check your internet connection.", ex);
        }
    }

    private static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
    }

    // ---------------------------------------------------------------- unpacking

    /// <summary>
    /// Copies one program out of a zip. The archive's own paths are never used for writing: the entry is found
    /// by file name and written to the path given here.
    /// </summary>
    internal static void ExtractFromZip(string zipPath, string programName, bool mustBeInBinFolder, string destination)
    {
        using var zip = ZipFile.OpenRead(zipPath);

        var entry = zip.Entries.FirstOrDefault(e =>
            e.Name == programName &&
            (!mustBeInBinFolder || e.FullName.Replace('\\', '/').Split('/').Reverse().Skip(1).FirstOrDefault() == "bin"))
            ?? throw new ToolInstallException($"{programName} wasn't found in the download.");

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var source = entry.Open();
        using var target = File.Create(destination);
        source.CopyTo(target);
    }

    private static async Task ExtractTarXzAsync(string archive, string directory, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("tar")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-xJf");
        psi.ArgumentList.Add(archive);
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(directory);

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new ToolInstallException("Couldn't start tar to unpack ffmpeg.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new ToolInstallException("Unpacking ffmpeg needs the tar program (with xz support), which wasn't found.", ex);
        }

        using (process)
        {
            var error = await process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0)
                throw new ToolInstallException("Unpacking ffmpeg failed: " + error.Trim());
        }
    }

    /// <summary>Finds a regular file called <paramref name="program"/> inside a "bin" folder of the unpacked archive.</summary>
    private static string FindProgram(string directory, string program)
    {
        foreach (var file in Directory.EnumerateFiles(directory, program, SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is null && Path.GetFileName(Path.GetDirectoryName(file)) == "bin")
                return file;
        }

        throw new ToolInstallException($"{program} wasn't found in the download.");
    }

    private static void MakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows()) return;

        File.SetUnixFileMode(path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    private static async Task RunVersionAsync(string program, string flag, string name, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add(flag);

        try
        {
            using var process = Process.Start(psi) ?? throw new ToolInstallException($"{name} wouldn't start.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));

            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            if (process.ExitCode != 0)
                throw new ToolInstallException($"{name} was downloaded but won't run on this computer: {(await error).Trim()}");

            _ = await output;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ToolInstallException($"{name} was downloaded but didn't start in time.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new ToolInstallException($"{name} was downloaded but won't run on this computer: {ex.Message}", ex);
        }
    }
}
