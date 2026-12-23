using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class ToolInstallerTests
{
    private const string Hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vt-tools-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private sealed class FakeServer(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var name = request.RequestUri!.AbsolutePath;
            return Task.FromResult(files.TryGetValue(name, out var data)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static ToolPlan Plan(ManagedTool tool, string archiveName, ArchiveKind kind, params string[] programs) =>
        new(tool, "Test " + tool, new Uri("https://example.test/dl/" + archiveName),
            new Uri("https://example.test/dl/checksums.txt"), kind, programs, "tiny");

    private static byte[] Script(string output) => System.Text.Encoding.UTF8.GetBytes($"#!/bin/sh\necho {output}\n");

    // ---------------------------------------------------------------- the catalog

    [Fact]
    public void LinuxPlansUseOfficialGitHubAssets()
    {
        var ytDlp = ToolCatalog.PlanFor(ManagedTool.YtDlp, windows: false, Architecture.X64)!;
        Assert.Equal("yt-dlp_linux", ytDlp.ArchiveName);
        Assert.Equal("github.com", ytDlp.Download.Host);
        Assert.Equal(ArchiveKind.None, ytDlp.Kind);

        var deno = ToolCatalog.PlanFor(ManagedTool.Deno, windows: false, Architecture.X64)!;
        Assert.Equal("deno-x86_64-unknown-linux-gnu.zip", deno.ArchiveName);
        Assert.Equal(["deno"], deno.Programs);

        var ffmpeg = ToolCatalog.PlanFor(ManagedTool.Ffmpeg, windows: false, Architecture.X64)!;
        Assert.Equal(ArchiveKind.TarXz, ffmpeg.Kind);
        Assert.Equal(["ffmpeg", "ffprobe"], ffmpeg.Programs);
        Assert.Equal("-version", ffmpeg.VersionFlag);
    }

    [Fact]
    public void WindowsPlansUseExeNames()
    {
        Assert.Equal("yt-dlp.exe", ToolCatalog.PlanFor(ManagedTool.YtDlp, windows: true, Architecture.X64)!.Programs[0]);
        Assert.Equal("deno.exe", ToolCatalog.PlanFor(ManagedTool.Deno, windows: true, Architecture.X64)!.Programs[0]);

        var ffmpeg = ToolCatalog.PlanFor(ManagedTool.Ffmpeg, windows: true, Architecture.X64)!;
        Assert.Equal(ArchiveKind.Zip, ffmpeg.Kind);
        Assert.Equal(["ffmpeg.exe", "ffprobe.exe"], ffmpeg.Programs);
    }

    [Fact]
    public void UnsupportedPlatformsHaveNoPlan()
    {
        Assert.Null(ToolCatalog.PlanFor(ManagedTool.YtDlp, windows: true, Architecture.Arm64));
        Assert.Null(ToolCatalog.PlanFor(ManagedTool.YtDlp, windows: false, Architecture.X86));
        Assert.NotNull(ToolCatalog.PlanFor(ManagedTool.YtDlp, windows: false, Architecture.Arm64));
    }

    // ---------------------------------------------------------------- checksums

    [Fact]
    public void FindsAFileInAChecksumList()
    {
        var text = $"{new string('a', 64)}  other.zip\n{Hash}  yt-dlp_linux\n{new string('b', 64)} *yt-dlp.exe\n";

        Assert.Equal(Hash, ToolInstaller.ParseChecksum(text, "yt-dlp_linux"));
        Assert.Equal(new string('b', 64), ToolInstaller.ParseChecksum(text, "yt-dlp.exe"));
        Assert.Null(ToolInstaller.ParseChecksum(text, "missing"));
    }

    [Fact]
    public void AcceptsASingleLineChecksumFile()
    {
        Assert.Equal(Hash, ToolInstaller.ParseChecksum(Hash + "\n", "deno.zip"));
        Assert.Equal(Hash, ToolInstaller.ParseChecksum($"{Hash}  anything.zip", "deno.zip"));
        Assert.Equal(Hash, ToolInstaller.ParseChecksum(Hash.ToUpperInvariant(), "deno.zip"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a checksum file")]
    [InlineData("abc123  deno.zip")]
    public void RejectsBadChecksumFiles(string text) => Assert.Null(ToolInstaller.ParseChecksum(text, "deno.zip"));

    // ---------------------------------------------------------------- installing (offline, with a fake server)

    [Fact]
    public async Task InstallsAProgramThatIsDownloadedAsIs()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = TempDir();
        try
        {
            var program = Script("2099.01.01");
            var server = new FakeServer(new()
            {
                ["/dl/yt-dlp_linux"] = program,
                ["/dl/checksums.txt"] = System.Text.Encoding.UTF8.GetBytes($"{Sha(program)}  yt-dlp_linux\n")
            });

            var installer = new ToolInstaller(new HttpClient(server), dir);
            var plan = Plan(ManagedTool.YtDlp, "yt-dlp_linux", ArchiveKind.None, "yt-dlp");
            var messages = new List<string>();

            Assert.False(installer.IsInstalled(plan));
            await installer.InstallAsync(plan, new Progress<string>(messages.Add));

            Assert.True(installer.IsInstalled(plan));
            Assert.Equal(program, await File.ReadAllBytesAsync(Path.Combine(dir, "yt-dlp")));
            Assert.True(File.GetUnixFileMode(Path.Combine(dir, "yt-dlp")).HasFlag(UnixFileMode.UserExecute));
            Assert.Empty(Directory.GetDirectories(dir)); // no leftover work folder
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ABadChecksumInstallsNothingAndKeepsTheOldVersion()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = TempDir();
        try
        {
            var existing = Path.Combine(dir, "yt-dlp");
            await File.WriteAllTextAsync(existing, "old version");

            var server = new FakeServer(new()
            {
                ["/dl/yt-dlp_linux"] = Script("tampered"),
                ["/dl/checksums.txt"] = System.Text.Encoding.UTF8.GetBytes($"{Hash}  yt-dlp_linux\n")
            });

            var installer = new ToolInstaller(new HttpClient(server), dir);
            var plan = Plan(ManagedTool.YtDlp, "yt-dlp_linux", ArchiveKind.None, "yt-dlp");

            var error = await Assert.ThrowsAsync<ToolInstallException>(() => installer.InstallAsync(plan));
            Assert.Contains("checksum", error.Message);
            Assert.Equal("old version", await File.ReadAllTextAsync(existing));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task AProgramThatWontRunIsNotInstalled()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = TempDir();
        try
        {
            var broken = System.Text.Encoding.UTF8.GetBytes("#!/bin/sh\nexit 3\n");
            var server = new FakeServer(new()
            {
                ["/dl/yt-dlp_linux"] = broken,
                ["/dl/checksums.txt"] = System.Text.Encoding.UTF8.GetBytes($"{Sha(broken)}  yt-dlp_linux\n")
            });

            var installer = new ToolInstaller(new HttpClient(server), dir);
            var plan = Plan(ManagedTool.YtDlp, "yt-dlp_linux", ArchiveKind.None, "yt-dlp");

            await Assert.ThrowsAsync<ToolInstallException>(() => installer.InstallAsync(plan));
            Assert.False(installer.IsInstalled(plan));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task AMissingFileOnTheServerGivesAFriendlyError()
    {
        var dir = TempDir();
        try
        {
            var installer = new ToolInstaller(new HttpClient(new FakeServer(new())), dir);
            var plan = Plan(ManagedTool.YtDlp, "yt-dlp_linux", ArchiveKind.None, "yt-dlp");

            var error = await Assert.ThrowsAsync<ToolInstallException>(() => installer.InstallAsync(plan));
            Assert.Contains("internet connection", error.Message);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task InstallsAProgramFromAZip()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = TempDir();
        try
        {
            var program = Script("deno 9.9.9");
            byte[] zip;
            using (var memory = new MemoryStream())
            {
                using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var entry = archive.CreateEntry("deno");
                    using var stream = entry.Open();
                    stream.Write(program);
                }
                zip = memory.ToArray();
            }

            var server = new FakeServer(new()
            {
                ["/dl/deno.zip"] = zip,
                ["/dl/checksums.txt"] = System.Text.Encoding.UTF8.GetBytes($"{Sha(zip)}  deno.zip\n")
            });

            var installer = new ToolInstaller(new HttpClient(server), dir);
            await installer.InstallAsync(Plan(ManagedTool.Deno, "deno.zip", ArchiveKind.Zip, "deno"));

            Assert.Equal(program, await File.ReadAllBytesAsync(Path.Combine(dir, "deno")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task InstallsFfmpegAndFfprobeFromATarXz()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/tar") && !File.Exists("/bin/tar")) return;

        var dir = TempDir();
        var build = TempDir();
        try
        {
            var inner = Path.Combine(build, "ffmpeg-master-latest-linux64-gpl", "bin");
            Directory.CreateDirectory(inner);
            await File.WriteAllBytesAsync(Path.Combine(inner, "ffmpeg"), Script("ffmpeg version test"));
            await File.WriteAllBytesAsync(Path.Combine(inner, "ffprobe"), Script("ffprobe version test"));
            await File.WriteAllTextAsync(Path.Combine(build, "ffmpeg-master-latest-linux64-gpl", "README"), "not a program");

            var archivePath = Path.Combine(build, "ffmpeg.tar.xz");
            var tar = System.Diagnostics.Process.Start("tar", ["-cJf", archivePath, "-C", build, "ffmpeg-master-latest-linux64-gpl"])!;
            await tar.WaitForExitAsync();
            Assert.Equal(0, tar.ExitCode);

            var data = await File.ReadAllBytesAsync(archivePath);
            var server = new FakeServer(new()
            {
                ["/dl/ffmpeg.tar.xz"] = data,
                ["/dl/checksums.txt"] = System.Text.Encoding.UTF8.GetBytes($"{Sha(data)}  ffmpeg.tar.xz\n")
            });

            var installer = new ToolInstaller(new HttpClient(server), dir);
            var plan = Plan(ManagedTool.Ffmpeg, "ffmpeg.tar.xz", ArchiveKind.TarXz, "ffmpeg", "ffprobe");
            await installer.InstallAsync(plan);

            Assert.True(installer.IsInstalled(plan));
            Assert.False(File.Exists(Path.Combine(dir, "README")));
        }
        finally
        {
            Directory.Delete(dir, true);
            Directory.Delete(build, true);
        }
    }

    // ---------------------------------------------------------------- unpacking safety

    [Fact]
    public void ZipPathsAreNeverUsedForWriting()
    {
        var dir = TempDir();
        try
        {
            var zipPath = Path.Combine(dir, "evil.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                using (var evil = zip.CreateEntry("../../escaped.txt").Open()) evil.Write([1, 2, 3]);
                using (var good = zip.CreateEntry("sub/dir/deno").Open()) good.Write([9, 9]);
            }

            var destination = Path.Combine(dir, "out", "deno");
            ToolInstaller.ExtractFromZip(zipPath, "deno", mustBeInBinFolder: false, destination);

            Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(destination));
            Assert.False(File.Exists(Path.Combine(dir, "..", "escaped.txt")));
            Assert.False(File.Exists(Path.Combine(dir, "escaped.txt")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ZipWithoutTheProgramIsAnError()
    {
        var dir = TempDir();
        try
        {
            var zipPath = Path.Combine(dir, "empty.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                zip.CreateEntry("readme.txt");

            Assert.Throws<ToolInstallException>(() =>
                ToolInstaller.ExtractFromZip(zipPath, "deno", false, Path.Combine(dir, "deno")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void FfmpegMustComeFromABinFolder()
    {
        var dir = TempDir();
        try
        {
            var zipPath = Path.Combine(dir, "ffmpeg.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                using (var decoy = zip.CreateEntry("ffmpeg-x/doc/ffmpeg").Open()) decoy.Write([1]);
                using (var real = zip.CreateEntry("ffmpeg-x/bin/ffmpeg").Open()) real.Write([2]);
            }

            var destination = Path.Combine(dir, "ffmpeg");
            ToolInstaller.ExtractFromZip(zipPath, "ffmpeg", mustBeInBinFolder: true, destination);
            Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(destination));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---------------------------------------------------------------- finding tools

    [Fact]
    public void ToolFoldersGoInFrontOfPathOnlyWhenTheyExist()
    {
        var real = TempDir();
        try
        {
            var path = string.Join(Path.PathSeparator, "/usr/bin", "/bin");
            var result = ToolLocator.WithToolDirectories(path, real, "/definitely/not/a/folder");

            Assert.StartsWith(real + Path.PathSeparator, result);
            Assert.DoesNotContain("/definitely/not", result);
            Assert.EndsWith("/usr/bin" + Path.PathSeparator + "/bin", result);

            // Calling it again does not repeat the folder.
            Assert.Equal(result, ToolLocator.WithToolDirectories(result, real));
            Assert.Equal(path, ToolLocator.WithToolDirectories(path, "/definitely/not/a/folder"));
        }
        finally { Directory.Delete(real, true); }
    }

    // ---------------------------------------------------------------- mpv from the system

    [Fact]
    public void PicksThePackageManagerAndNeedsPkexec()
    {
        var dnf = SystemPackages.PlanForMpv(linux: true, c => c is "pkexec" or "dnf")!;
        Assert.Equal("dnf", dnf.Manager);
        Assert.Equal("pkexec dnf install -y mpv mpv-libs", dnf.Display);

        Assert.Equal("apt", SystemPackages.PlanForMpv(true, c => c is "pkexec" or "apt-get")!.Manager);
        Assert.Equal("pacman", SystemPackages.PlanForMpv(true, c => c is "pkexec" or "pacman")!.Manager);
        Assert.Equal("zypper", SystemPackages.PlanForMpv(true, c => c is "pkexec" or "zypper")!.Manager);

        Assert.Null(SystemPackages.PlanForMpv(true, c => c == "dnf")); // no pkexec
        Assert.Null(SystemPackages.PlanForMpv(true, c => c == "pkexec")); // no known manager
        Assert.Null(SystemPackages.PlanForMpv(linux: false, _ => true));
    }
}
