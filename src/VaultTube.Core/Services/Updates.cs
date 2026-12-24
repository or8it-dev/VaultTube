using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VaultTube.Core.Services;

/// <summary>How this copy of VaultTube was installed, which decides how it can be updated.</summary>
/// <summary>Where updates come from: tagged production releases, or a build of every commit.</summary>
public enum UpdateChannel
{
    Stable,
    Dev
}

public enum InstallKind
{
    Unknown,
    Deb,
    Rpm,
    AppImage,
    Flatpak,
    WindowsInstaller,
    WindowsPortable
}

public sealed record ReleaseAsset(string Name, string Url, long Size);

public sealed record ReleaseInfo(Version Version, string Tag, string Notes, IReadOnlyList<ReleaseAsset> Assets);

public sealed record UpdateOffer(ReleaseInfo Release, ReleaseAsset? Asset, ReleaseAsset? Checksums);

/// <summary>The program and arguments that install a downloaded update.</summary>
public sealed record UpdateCommand(string Program, IReadOnlyList<string> Arguments, bool NeedsRestart, string Description);

public static class AppInfo
{
    public const string DefaultRepository = "void-dev3d/VaultTube";
    public const string FlatpakId = "io.github.voiddev3d.VaultTube";

    /// <summary>The running version, such as 0.16.0 (set in Directory.Build.props).</summary>
    public static Version CurrentVersion => Normalize(typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0, 0, 0));

    /// <summary>Always four numbers (missing ones become 0) so versions compare properly; the fourth is the dev build number.</summary>
    public static Version Normalize(Version v) => new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));

    /// <summary>"0.17.0" for a release, "0.17.0 dev build 123" for a dev build.</summary>
    public static string Format(Version v) =>
        v.Revision > 0 ? $"{v.Major}.{v.Minor}.{v.Build} dev build {v.Revision}" : $"{v.Major}.{v.Minor}.{v.Build}";

    public static string ChannelId(UpdateChannel channel) => channel == UpdateChannel.Dev ? "dev" : "stable";

    public static UpdateChannel ParseChannel(string? id) =>
        string.Equals(id, "dev", StringComparison.OrdinalIgnoreCase) ? UpdateChannel.Dev : UpdateChannel.Stable;
}

/// <summary>Works out how the app was installed from its folder and environment (pure, so it can be tested).</summary>
public static class InstallDetector
{
    public static InstallKind Detect(bool isWindows, string baseDir, Func<string, bool> fileExists, Func<string, string?> env)
    {
        if (isWindows)
            return fileExists(Path.Combine(baseDir, "unins000.exe")) ? InstallKind.WindowsInstaller : InstallKind.WindowsPortable;

        if (!string.IsNullOrEmpty(env("FLATPAK_ID")) || fileExists("/.flatpak-info")) return InstallKind.Flatpak;
        if (!string.IsNullOrEmpty(env("APPIMAGE"))) return InstallKind.AppImage;

        var inSystemDir = baseDir.StartsWith("/usr/lib/vaulttube", StringComparison.Ordinal)
                          || baseDir.StartsWith("/opt/vaulttube", StringComparison.Ordinal);
        if (!inSystemDir) return InstallKind.Unknown;

        // The package files say which manager owns the install.
        if (fileExists("/usr/lib/vaulttube/.package-deb")) return InstallKind.Deb;
        if (fileExists("/usr/lib/vaulttube/.package-rpm")) return InstallKind.Rpm;
        if (fileExists("/usr/bin/dpkg")) return InstallKind.Deb;
        if (fileExists("/usr/bin/rpm")) return InstallKind.Rpm;
        return InstallKind.Unknown;
    }
}

/// <summary>Looks for a newer VaultTube in the GitHub releases and works out which file and command apply.</summary>
public sealed class UpdateChecker
{
    private readonly HttpClient _http;
    private readonly string _repository;

    public UpdateChecker(HttpClient http, string repository = AppInfo.DefaultRepository)
    {
        if (!Regex.IsMatch(repository, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
            throw new ArgumentException("The update repository must look like owner/name.", nameof(repository));

        _http = http;
        _repository = repository;
    }

    public string Repository => _repository;

    /// <summary>Returns an offer when the latest release is newer than <paramref name="current"/>, otherwise null.</summary>
    public async Task<UpdateOffer?> CheckAsync(Version current, InstallKind kind, UpdateChannel channel = UpdateChannel.Stable, CancellationToken ct = default)
    {
        current = AppInfo.Normalize(current);

        // Stable: the newest tagged release. Dev: the release tagged "dev", which every commit replaces.
        var path = channel == UpdateChannel.Dev ? "releases/tags/dev" : "releases/latest";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{_repository}/{path}");
        request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        request.Headers.TryAddWithoutValidation("User-Agent", "VaultTube-updater");

        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no releases yet (or a private repo)
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct);
        var release = channel == UpdateChannel.Dev ? ParseDevRelease(json) : ParseRelease(json);
        if (release is null || release.Version <= current) return null;

        var asset = PickAsset(release.Assets, kind, release.Version);
        var sums = release.Assets.FirstOrDefault(a => a.Name.Equals("SHA256SUMS", StringComparison.Ordinal));
        return new UpdateOffer(release, asset, sums);
    }

    /// <summary>Reads a GitHub "latest release" response. Drafts, prereleases and odd tags give null.</summary>
    public ReleaseInfo? ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;

        var tag = Str(root, "tag_name");
        if (tag is null || !TryParseVersion(tag, out var version)) return null;

        return new ReleaseInfo(version, tag, Str(root, "body") ?? "", ReadAssets(root));
    }

    private static List<ReleaseAsset> ReadAssets(JsonElement root)
    {
        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in list.EnumerateArray())
            {
                var name = Str(a, "name");
                var url = Str(a, "browser_download_url");
                if (name is null || url is null || !IsTrustedDownload(url) || !IsSafeFileName(name)) continue;
                assets.Add(new ReleaseAsset(name, url, a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0));
            }
        }

        return assets;
    }

    /// <summary>
    /// Reads the "dev" release. Its tag never changes, so the build's version is written in the release text
    /// as a line "version: 0.17.0.123".
    /// </summary>
    public ReleaseInfo? ParseDevRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || Bool(root, "draft")) return null;

        var body = Str(root, "body") ?? "";
        var m = Regex.Match(body, @"^\s*version:\s*(\S+)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (!m.Success || !TryParseVersion(m.Groups[1].Value, out var version)) return null;

        return new ReleaseInfo(version, "dev", body, ReadAssets(root));
    }

    public static bool TryParseVersion(string tag, out Version version)
    {
        var text = tag.Trim().TrimStart('v', 'V');
        var dash = text.IndexOfAny(['-', '+']);
        if (dash >= 0) text = text[..dash];
        if (Version.TryParse(text, out var parsed) && parsed.Major >= 0)
        {
            version = AppInfo.Normalize(parsed);
            return true;
        }

        version = new Version(0, 0, 0, 0);
        return false;
    }

    /// <summary>Only https downloads from GitHub's own hosts are ever followed.</summary>
    public static bool IsTrustedDownload(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        var host = uri.Host.ToLowerInvariant();
        return host == "github.com" || host == "objects.githubusercontent.com" || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    public static bool IsSafeFileName(string name) =>
        name.Length is > 0 and < 120
        && Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9._+-]*$")
        && !name.Contains("..", StringComparison.Ordinal);

    /// <summary>Picks the release file that matches how the app was installed. Naming is set by the release workflow.</summary>
    public static ReleaseAsset? PickAsset(IReadOnlyList<ReleaseAsset> assets, InstallKind kind, Version version)
    {
        bool Has(ReleaseAsset a, string suffix) => a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            InstallKind.Deb => assets.FirstOrDefault(a => Has(a, "_amd64.deb")),
            InstallKind.Rpm => assets.FirstOrDefault(a => Has(a, ".x86_64.rpm")),
            InstallKind.AppImage => assets.FirstOrDefault(a => Has(a, "-x86_64.AppImage")),
            InstallKind.WindowsInstaller => assets.FirstOrDefault(a => Has(a, "-win-x64-setup.exe")),
            InstallKind.WindowsPortable => assets.FirstOrDefault(a => Has(a, "-win-x64-portable.exe")),
            _ => null
        };
    }

    /// <summary>Finds the expected SHA-256 of a file in a "sha256sum" style list (hash, space, optional *, name).</summary>
    public static string? FindChecksum(string sumsText, string fileName)
    {
        foreach (var line in sumsText.Split('\n'))
        {
            var m = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
            if (m.Success && m.Groups[2].Value.Trim() == fileName) return m.Groups[1].Value.ToLowerInvariant();
        }

        return null;
    }

    public static async Task<string> Sha256Async(string path, CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
    }

    /// <summary>Downloads an offered file into <paramref name="directory"/>, checking it against SHA256SUMS when the release has one.</summary>
    public async Task<string> DownloadAsync(UpdateOffer offer, string directory, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var asset = offer.Asset ?? throw new InvalidOperationException("This release has no file for the way VaultTube is installed.");
        if (!IsTrustedDownload(asset.Url) || !IsSafeFileName(asset.Name)) throw new InvalidOperationException("Refusing an untrusted download address.");

        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, asset.Name);

        using (var response = await _http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? asset.Size;
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(target);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        if (offer.Checksums is { } sums && IsTrustedDownload(sums.Url))
        {
            var text = await _http.GetStringAsync(sums.Url, ct);
            var expected = FindChecksum(text, asset.Name);
            if (expected is null || expected != await Sha256Async(target, ct))
            {
                File.Delete(target);
                throw new InvalidOperationException("The downloaded file doesn't match its checksum, so it was deleted.");
            }
        }

        return target;
    }

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>Builds the command that installs a downloaded update for each kind of install.</summary>
public static class UpdateInstaller
{
    public static UpdateCommand? CommandFor(InstallKind kind, string file, bool hasDnf)
    {
        switch (kind)
        {
            case InstallKind.Deb:
                return new UpdateCommand("pkexec", ["apt-get", "install", "-y", file], true, "Installing the .deb (asks for your password)");
            case InstallKind.Rpm:
                return hasDnf
                    ? new UpdateCommand("pkexec", ["dnf", "install", "-y", file], true, "Installing the .rpm (asks for your password)")
                    : new UpdateCommand("pkexec", ["rpm", "-U", file], true, "Installing the .rpm (asks for your password)");
            case InstallKind.WindowsInstaller:
                return new UpdateCommand(file, ["/SILENT", "/CLOSEAPPLICATIONS", "/RESTARTAPPLICATIONS"], true, "Running the installer");
            default:
                return null; // AppImage and portable swap files themselves; Flatpak updates through Flatpak.
        }
    }

    public const string FlatpakHint = "Update with: flatpak update " + AppInfo.FlatpakId;
}
