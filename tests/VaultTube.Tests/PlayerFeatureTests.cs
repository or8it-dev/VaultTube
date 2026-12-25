using Xunit;
using System.Net;
using VaultTube.Core.Models;
using VaultTube.Core.Mpv;
using VaultTube.Core.Services;

namespace VaultTube.Tests;

public class PlaybackStatsTests
{
    private static IReadOnlyList<string> Read(Dictionary<string, string> values) =>
        PlaybackStats.Read(name => values.TryGetValue(name, out var v) ? v : null);

    [Fact]
    public void ShowsResolutionFrameRateAndBitrates()
    {
        var lines = Read(new()
        {
            ["video-params/w"] = "3840", ["video-params/h"] = "2160", ["container-fps"] = "59.94",
            ["video-format"] = "vp9", ["video-bitrate"] = "14200000", ["audio-codec-name"] = "opus", ["audio-bitrate"] = "129000",
            ["hwdec-current"] = "vaapi-copy", ["frame-drop-count"] = "2", ["decoder-frame-drop-count"] = "1", ["demuxer-cache-duration"] = "18.4"
        });

        Assert.Contains(lines, l => l.Contains("3840 x 2160"));
        Assert.Contains(lines, l => l.Contains("59.94 fps"));
        Assert.Contains(lines, l => l.Contains("VP9") && l.Contains("14.2 Mbps"));
        Assert.Contains(lines, l => l.Contains("opus") && l.Contains("129 kbps"));
        Assert.Contains(lines, l => l.Contains("vaapi-copy"));
        Assert.Contains(lines, l => l.Contains("3 frames"));
        Assert.Contains(lines, l => l.Contains("18 s"));
    }

    [Fact]
    public void LeavesOutWhatIsNotKnownAndSaysSoftwareDecoding()
    {
        var lines = Read(new() { ["video-params/w"] = "1920", ["video-params/h"] = "1080", ["hwdec-current"] = "no" });

        Assert.DoesNotContain(lines, l => l.StartsWith("Bitrate"));
        Assert.Contains(lines, l => l.Contains("software"));
        Assert.Contains(lines, l => l.Contains("player.log"));
    }

    [Fact]
    public void BeforeAVideoIsDecodedItSaysWaitingInsteadOfGuessingSoftware()
    {
        var lines = Read(new() { ["hwdec-current"] = "" });

        Assert.Single(lines);
        Assert.Contains(lines, l => l.Contains("Waiting"));
    }

    [Fact]
    public void IgnoresGarbageNumbers() =>
        Assert.DoesNotContain(Read(new() { ["video-params/w"] = "abc", ["video-params/h"] = "NaN" }), l => l.StartsWith("Resolution"));
}

public class SponsorBlockTests
{
    private sealed class Server(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? LastUri;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private const string Id = "dQw4w9WgXcQ";

    private static string Reply(string videoId, string segments) =>
        $"[{{\"videoID\":\"{videoId}\",\"segments\":[{segments}]}}]";

    [Fact]
    public async Task SendsOnlyAHashPrefixAndReadsSegmentsInOrder()
    {
        var server = new Server(HttpStatusCode.OK, Reply(Id,
            "{\"category\":\"sponsor\",\"actionType\":\"skip\",\"segment\":[60.5,90]}," +
            "{\"category\":\"selfpromo\",\"actionType\":\"skip\",\"segment\":[10,20]}"));
        var service = new SponsorBlockService(new HttpClient(server));

        var segments = await service.GetSegmentsAsync(Id);

        Assert.Equal(2, segments.Count);
        Assert.Equal(10, segments[0].Start);
        Assert.Equal("sponsor", segments[1].Category);
        Assert.DoesNotContain(Id, server.LastUri!.ToString());
        Assert.Contains("/api/skipSegments/" + SponsorBlockService.HashPrefix(Id), server.LastUri.ToString());
    }

    [Fact]
    public async Task ANotFoundReplyMeansNoSegments()
    {
        var service = new SponsorBlockService(new HttpClient(new Server(HttpStatusCode.NotFound, "Not Found")));
        Assert.Empty(await service.GetSegmentsAsync(Id));
    }

    [Fact]
    public async Task AnInvalidVideoIdNeverReachesTheServer()
    {
        var server = new Server(HttpStatusCode.OK, "[]");
        var service = new SponsorBlockService(new HttpClient(server));

        Assert.Empty(await service.GetSegmentsAsync("../../etc"));
        Assert.Null(server.LastUri);
    }

    [Fact]
    public void IgnoresOtherVideosOtherCategoriesAndBadSegments()
    {
        var json = "[" +
            $"{{\"videoID\":\"AAAAAAAAAAA\",\"segments\":[{{\"category\":\"sponsor\",\"segment\":[1,2]}}]}}," +
            $"{{\"videoID\":\"{Id}\",\"segments\":[" +
            "{\"category\":\"music_offtopic\",\"segment\":[5,9]}," +
            "{\"category\":\"sponsor\",\"actionType\":\"mute\",\"segment\":[5,9]}," +
            "{\"category\":\"sponsor\",\"segment\":[9,5]}," +
            "{\"category\":\"sponsor\",\"segment\":[-3,4]}," +
            "{\"category\":\"sponsor\",\"segment\":[1]}," +
            "{\"category\":\"sponsor\",\"segment\":[30,45]}]}]";

        var segments = SponsorBlockService.Parse(json, Id, ["sponsor"]);

        Assert.Single(segments);
        Assert.Equal(30, segments[0].Start);
    }

    [Fact]
    public void FindsTheSegmentThePositionIsInside()
    {
        var segments = new[] { new SponsorSegment(10, 20, "sponsor"), new SponsorSegment(50, 60, "selfpromo") };

        Assert.Null(SponsorBlockService.SegmentAt(segments, 5));
        Assert.Equal(20, SponsorBlockService.SegmentAt(segments, 12)!.End);
        Assert.Null(SponsorBlockService.SegmentAt(segments, 20));      // already at the end: don't loop
        Assert.Equal(60, SponsorBlockService.SegmentAt(segments, 49.98)!.End); // just before the start counts
    }
}

public class EnginePropertyTests
{
    [Fact]
    public void ReadsPropertiesFromARealHeadlessEngine()
    {
        if (!MpvEngine.IsLibraryAvailable()) return;

        using var engine = new MpvEngine("no", 100, headless: true);
        Assert.Equal("100", engine.GetProperty("volume")?.Split('.')[0]);
        Assert.Null(engine.GetProperty("definitely-not-a-property"));

        engine.SetHardwareDecoder("nvdec-copy");
        Assert.Equal("nvdec-copy", engine.GetProperty("hwdec"));
        engine.SetHardwareDecoder("bad value; rm -rf");   // unsafe values are ignored
        Assert.Equal("nvdec-copy", engine.GetProperty("hwdec"));
    }
}

public class AvatarPaletteTests
{
    [Fact]
    public void TheSameChannelAlwaysGetsTheSameColor() =>
        Assert.Equal(AvatarPalette.For("Retro Engineer"), AvatarPalette.For("  retro engineer "));

    [Fact]
    public void EmptyNamesGetTheFirstColorAndOthersStayInThePalette()
    {
        Assert.Equal(AvatarPalette.Colors[0], AvatarPalette.For(null));
        Assert.Contains(AvatarPalette.For("Deep Time"), AvatarPalette.Colors);
    }

    [Fact]
    public void DifferentChannelsSpreadOverSeveralColors()
    {
        var used = new HashSet<string>();
        foreach (var name in new[] { "A", "B", "C", "Retro Engineer", "Deep Time", "BrickMech", "Watchmaker Diaries", "Kurzgesagt", "Veritasium", "Mark Rober" })
            used.Add(AvatarPalette.For(name));

        Assert.True(used.Count >= 4);
    }
}

public class ShortsFilterTests
{
    private sealed class Fake : HttpMessageHandler
    {
        public int Calls;
        public System.Net.HttpStatusCode Status = System.Net.HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (Status == System.Net.HttpStatusCode.InternalServerError) throw new HttpRequestException("boom");
            return Task.FromResult(new HttpResponseMessage(Status) { RequestMessage = request });
        }
    }

    private static VaultTube.Core.Models.SearchResult R(string title, double? dur) =>
        new() { Id = "abcdefghijk", Title = title, DurationSeconds = dur };

    [Fact]
    public void ShortsUrlsAreRecognised()
    {
        Assert.True(VaultTube.Core.Services.ShortsFilter.IsShortsUrl("https://www.youtube.com/shorts/abcdefghijk"));
        Assert.True(VaultTube.Core.Services.ShortsFilter.IsShortsUrl("youtube.com/shorts/abcdefghijk"));
        Assert.False(VaultTube.Core.Services.ShortsFilter.IsShortsUrl("https://www.youtube.com/watch?v=abcdefghijk"));
        Assert.False(VaultTube.Core.Services.ShortsFilter.IsShortsUrl(null));
    }

    [Fact]
    public void SearchResultsAreJudgedByLengthAndHashtag()
    {
        Assert.True(VaultTube.Core.Services.ShortsFilter.LooksLikeShort(R("cat", 30)));
        Assert.True(VaultTube.Core.Services.ShortsFilter.LooksLikeShort(R("Funny #Shorts", 300)));
        Assert.False(VaultTube.Core.Services.ShortsFilter.LooksLikeShort(R("Long video", 600)));
        Assert.False(VaultTube.Core.Services.ShortsFilter.LooksLikeShort(R("No duration", null)));
        Assert.False(VaultTube.Core.Services.ShortsFilter.LooksLikeShort(R("#shortsmith talk", 600)));
        var kept = VaultTube.Core.Services.ShortsFilter.Remove(new[] { R("a", 20), R("b", 500) });
        Assert.Single(kept);
    }

    [Fact]
    public async Task StayingOnShortsMeansShort_AndRedirectMeansNot_AndResultsAreCached()
    {
        var fake = new Fake();
        var filter = new VaultTube.Core.Services.ShortsFilter(new HttpClient(fake));
        Assert.True(await filter.IsShortAsync("abcdefghijk"));
        Assert.True(await filter.IsShortAsync("abcdefghijk"));
        Assert.Equal(1, fake.Calls);

        fake.Status = System.Net.HttpStatusCode.SeeOther;
        Assert.False(await filter.IsShortAsync("bbbbbbbbbbb"));
    }

    [Fact]
    public async Task NetworkErrorsKeepTheVideoAndAreNotRemembered()
    {
        var fake = new Fake { Status = System.Net.HttpStatusCode.InternalServerError };
        var filter = new VaultTube.Core.Services.ShortsFilter(new HttpClient(fake));
        Assert.False(await filter.IsShortAsync("abcdefghijk"));
        fake.Status = System.Net.HttpStatusCode.OK;
        Assert.True(await filter.IsShortAsync("abcdefghijk"));
        Assert.False(await new VaultTube.Core.Services.ShortsFilter().IsShortAsync("abcdefghijk"));
        Assert.False(await filter.IsShortAsync("not an id"));
    }

    [Fact]
    public async Task FeedKeepsLongVideosAndDropsShorts()
    {
        var fake = new Fake();
        var filter = new VaultTube.Core.Services.ShortsFilter(new HttpClient(fake));
        var entries = new[]
        {
            new VaultTube.Core.Models.FeedEntry { VideoId = "aaaaaaaaaaa", Title = "x #shorts", Published = DateTimeOffset.UtcNow },
            new VaultTube.Core.Models.FeedEntry { VideoId = "bbbbbbbbbbb", Title = "checked online", Published = DateTimeOffset.UtcNow },
            new VaultTube.Core.Models.FeedEntry { VideoId = "ccccccccccc", Title = "old", Published = DateTimeOffset.UtcNow.AddDays(-90) },
        };
        fake.Status = System.Net.HttpStatusCode.SeeOther; // everything online is "not a short"
        var kept = await filter.RemoveAsync(entries);
        Assert.Equal(new[] { "bbbbbbbbbbb", "ccccccccccc" }, kept.Select(e => e.VideoId).OrderBy(x => x).ToArray());
        Assert.Equal(1, fake.Calls); // only the recent, non-hashtag one was asked
    }
}

public class TweenTests
{
    [Fact]
    public void EasingCurvesStartAtZeroEndAtOneAndNeverOvershoot()
    {
        foreach (Func<double, double> f in new Func<double, double>[] { Easing.Linear, Easing.OutCubic, Easing.InOutCubic })
        {
            Assert.Equal(0, f(0), 6);
            Assert.Equal(1, f(1), 6);
            Assert.Equal(0, f(-5), 6);
            Assert.Equal(1, f(5), 6);
            for (var t = 0.0; t <= 1.0; t += 0.05) Assert.True(f(t) is >= 0 and <= 1);
        }
        Assert.True(Easing.OutCubic(0.5) > 0.5);
        Assert.Equal(0.5, Easing.InOutCubic(0.5), 6);
    }

    [Fact]
    public void GlidesToTargetWithoutSnapping()
    {
        var t = new Tween(0, 1.0, Easing.OutCubic);
        t.MoveTo(100);
        Assert.True(t.IsMoving);
        Assert.Equal(0, t.Value);

        var last = 0.0;
        var biggestJump = 0.0;
        while (t.IsMoving)
        {
            t.Step(1.0 / 60);
            biggestJump = Math.Max(biggestJump, t.Value - last);
            last = t.Value;
        }
        Assert.Equal(100, t.Value);
        Assert.True(biggestJump < 10); // never a one-frame jump anywhere near the full distance
    }

    [Fact]
    public void RetargetingStartsFromWhereItIs()
    {
        var t = new Tween(0, 1.0, Easing.Linear);
        t.MoveTo(10);
        t.Step(0.5);
        Assert.Equal(5, t.Value, 6);
        t.MoveTo(0);
        Assert.Equal(5, t.Value, 6);
        t.Step(0.5);
        Assert.Equal(2.5, t.Value, 6);
        t.Step(1);
        Assert.Equal(0, t.Value);
        Assert.False(t.IsMoving);
        Assert.False(t.Step(1));
    }

    [Fact]
    public void JumpAndSameTargetDoNothingAnimated()
    {
        var t = new Tween(3);
        t.MoveTo(3);
        Assert.False(t.IsMoving);
        t.MoveTo(9);
        t.Jump(1);
        Assert.False(t.IsMoving);
        Assert.Equal(1, t.Value);
        Assert.Equal(1, t.Target);
    }
}

public class V016CoreTests
{
    [Fact]
    public void ChaptersAreParsedAndLookedUp()
    {
        var json = @"{""id"":""abcdefghijk"",""title"":""t"",""webpage_url"":""u"",""chapters"":[
          {""start_time"":0,""end_time"":60,""title"":""Intro""},
          {""start_time"":60,""end_time"":300,""title"":""  ""},
          {""start_time"":300,""end_time"":200,""title"":""bad""},
          ""junk""]}";
        var info = YtDlpService.ParseVideoInfo(json);
        Assert.Equal(2, info.Chapters.Count);
        Assert.Equal("Intro", info.Chapters[0].Title);
        Assert.Equal("Chapter 2", info.Chapters[1].Title);
        Assert.Equal("Intro", VaultTube.Core.Models.VideoChapter.At(info.Chapters, 30)!.Title);
        Assert.Equal("Chapter 2", VaultTube.Core.Models.VideoChapter.At(info.Chapters, 60)!.Title);
        Assert.Null(VaultTube.Core.Models.VideoChapter.At(info.Chapters, 999));
        Assert.Empty(YtDlpService.ParseVideoInfo("{\"id\":\"abcdefghijk\"}").Chapters);
    }

    [Fact]
    public void FilenameTemplatesAreWhitelisted()
    {
        Assert.Equal(DownloadArguments.OutputTemplate, DownloadArguments.SafeTemplate(null));
        Assert.Equal(DownloadArguments.OutputTemplate, DownloadArguments.SafeTemplate("  "));
        Assert.Equal("%(title)s [%(id)s].%(ext)s", DownloadArguments.SafeTemplate("%(title)s [%(id)s]"));
        Assert.Equal("%(channel)s - %(title.80B)s.%(ext)s", DownloadArguments.SafeTemplate("%(channel)s - %(title.80B)s.%(ext)s"));
        Assert.Equal(DownloadArguments.OutputTemplate, DownloadArguments.SafeTemplate("../%(title)s"));
        Assert.Equal(DownloadArguments.OutputTemplate, DownloadArguments.SafeTemplate("a/%(title)s"));
        Assert.Equal(DownloadArguments.OutputTemplate, DownloadArguments.SafeTemplate("%(title)s;rm"));
        Assert.Equal(DownloadArguments.OutputTemplate, DownloadArguments.SafeTemplate("%(filepath)s"));
        Assert.Equal(DownloadArguments.OutputTemplate, DownloadArguments.SafeTemplate("%(title)s..x"));
        Assert.Equal(DownloadArguments.OutputTemplate, DownloadArguments.SafeTemplate(new string('a', 300)));

        var args = DownloadArguments.Build("https://youtu.be/abcdefghijk",
            new VaultTube.Core.Models.DownloadOptions("/tmp", FilenameTemplate: "%(title)s"));
        var o = args.ToList().IndexOf("-o");
        Assert.Equal("%(title)s.%(ext)s", args[o + 1]);
    }

    [Fact]
    public void SponsorCategoriesAreCleaned()
    {
        Assert.Equal(SponsorBlockService.DefaultCategories, SponsorBlockService.CleanCategories(null));
        Assert.Equal(SponsorBlockService.DefaultCategories, SponsorBlockService.CleanCategories(new[] { "bogus" }));
        Assert.Equal(new[] { "sponsor", "outro" }, SponsorBlockService.CleanCategories(new[] { "outro", "x", "sponsor", "sponsor" }).ToArray());
    }
}

public class ChannelPageTests
{
    private const string Json = @"{""channel"":""Cool Chan - Videos"",""description"":""About me"",""channel_follower_count"":1234,
      ""entries"":[{""id"":""abcdefghijk"",""title"":""One"",""duration"":100,""view_count"":5},
                   {""id"":""short"",""title"":""bad id""},
                   {""id"":""bbbbbbbbbbb"",""title"":""Two"",""channel"":""Guest"",""channel_id"":""UCaaaaaaaaaaaaaaaaaaaaaa""}]}";

    [Fact]
    public void ChannelPageIsParsed()
    {
        var page = YtDlpService.ParseChannelPage(Json, "UCbbbbbbbbbbbbbbbbbbbbbb");
        Assert.Equal("Cool Chan", page.Name);
        Assert.Equal("About me", page.Description);
        Assert.Equal(1234L, page.FollowerCount);
        Assert.Equal(2, page.Videos.Count);
        Assert.Equal("UCbbbbbbbbbbbbbbbbbbbbbb", page.Videos[0].ChannelId);
        Assert.Equal("Cool Chan", page.Videos[0].Channel);
        Assert.Equal("Guest", page.Videos[1].Channel);
    }

    [Fact]
    public void SearchResultsCarryAValidChannelIdOnly()
    {
        var json = @"{""entries"":[{""id"":""abcdefghijk"",""title"":""a"",""channel_id"":""UCaaaaaaaaaaaaaaaaaaaaaa""},
                                  {""id"":""bbbbbbbbbbb"",""title"":""b"",""channel_id"":""nope""}]}";
        var r = YtDlpService.ParseSearchResults(json);
        Assert.Equal("UCaaaaaaaaaaaaaaaaaaaaaa", r[0].ChannelId);
        Assert.Null(r[1].ChannelId);
    }
}

public class UpdateTests
{
    private static readonly UpdateChecker Checker = new(new HttpClient());

    private const string ReleaseJson = @"{""tag_name"":""v0.17.0"",""draft"":false,""prerelease"":false,""body"":""notes"",
      ""assets"":[
        {""name"":""vaulttube_0.17.0_amd64.deb"",""browser_download_url"":""https://github.com/or8it-dev/VaultTube/releases/download/v0.17.0/vaulttube_0.17.0_amd64.deb"",""size"":10},
        {""name"":""vaulttube-0.17.0-1.x86_64.rpm"",""browser_download_url"":""https://github.com/or8it-dev/VaultTube/releases/download/v0.17.0/vaulttube-0.17.0-1.x86_64.rpm"",""size"":10},
        {""name"":""VaultTube-0.17.0-x86_64.AppImage"",""browser_download_url"":""https://github.com/or8it-dev/VaultTube/releases/download/v0.17.0/a"",""size"":10},
        {""name"":""VaultTube-0.17.0-win-x64-setup.exe"",""browser_download_url"":""https://github.com/or8it-dev/VaultTube/releases/download/v0.17.0/b"",""size"":10},
        {""name"":""VaultTube-0.17.0-win-x64-portable.exe"",""browser_download_url"":""https://github.com/or8it-dev/VaultTube/releases/download/v0.17.0/c"",""size"":10},
        {""name"":""evil.exe"",""browser_download_url"":""https://evil.example.com/evil.exe"",""size"":10},
        {""name"":""../x.deb"",""browser_download_url"":""https://github.com/x"",""size"":10},
        {""name"":""SHA256SUMS"",""browser_download_url"":""https://github.com/or8it-dev/VaultTube/releases/download/v0.17.0/SHA256SUMS"",""size"":10}]}";

    [Fact]
    public void ReleaseIsParsedAndUntrustedAssetsDropped()
    {
        var r = Checker.ParseRelease(ReleaseJson)!;
        Assert.Equal(new Version(0, 17, 0, 0), r.Version);
        Assert.Equal(6, r.Assets.Count);
        Assert.Null(Checker.ParseRelease(ReleaseJson.Replace("\"prerelease\":false", "\"prerelease\":true")));
        Assert.Null(Checker.ParseRelease(ReleaseJson.Replace("v0.17.0\"", "nightly\"")));
    }

    [Fact]
    public void AssetMatchesTheInstallKind()
    {
        var r = Checker.ParseRelease(ReleaseJson)!;
        Assert.EndsWith(".deb", UpdateChecker.PickAsset(r.Assets, InstallKind.Deb, r.Version)!.Name);
        Assert.EndsWith(".rpm", UpdateChecker.PickAsset(r.Assets, InstallKind.Rpm, r.Version)!.Name);
        Assert.EndsWith(".AppImage", UpdateChecker.PickAsset(r.Assets, InstallKind.AppImage, r.Version)!.Name);
        Assert.EndsWith("setup.exe", UpdateChecker.PickAsset(r.Assets, InstallKind.WindowsInstaller, r.Version)!.Name);
        Assert.EndsWith("portable.exe", UpdateChecker.PickAsset(r.Assets, InstallKind.WindowsPortable, r.Version)!.Name);
        Assert.Null(UpdateChecker.PickAsset(r.Assets, InstallKind.Flatpak, r.Version));
        Assert.Null(UpdateChecker.PickAsset(r.Assets, InstallKind.Unknown, r.Version));
    }

    [Fact]
    public void VersionsAndDownloadHostsAreChecked()
    {
        Assert.True(UpdateChecker.TryParseVersion("v1.2.3-beta", out var v));
        Assert.Equal(new Version(1, 2, 3, 0), v);
        Assert.True(UpdateChecker.TryParseVersion("0.17", out var w));
        Assert.Equal(new Version(0, 17, 0, 0), w);
        Assert.False(UpdateChecker.TryParseVersion("latest", out _));
        Assert.True(UpdateChecker.IsTrustedDownload("https://objects.githubusercontent.com/x"));
        Assert.False(UpdateChecker.IsTrustedDownload("http://github.com/x"));
        Assert.False(UpdateChecker.IsTrustedDownload("https://github.com.evil.com/x"));
        Assert.False(UpdateChecker.IsSafeFileName("a/b.deb"));
        Assert.False(UpdateChecker.IsSafeFileName("-rf"));
        Assert.Throws<ArgumentException>(() => new UpdateChecker(new HttpClient(), "bad repo;x"));
    }

    [Fact]
    public void ChecksumsAreFound()
    {
        var hash = new string('a', 64);
        var text = hash + "  VaultTube-1.AppImage\n" + new string('b', 64) + " *other.deb\n";
        Assert.Equal(hash, UpdateChecker.FindChecksum(text, "VaultTube-1.AppImage"));
        Assert.Equal(new string('b', 64), UpdateChecker.FindChecksum(text, "other.deb"));
        Assert.Null(UpdateChecker.FindChecksum(text, "missing"));
    }

    [Fact]
    public void InstallKindIsDetected()
    {
        Func<string, string?> noEnv = _ => null;
        Assert.Equal(InstallKind.WindowsInstaller, InstallDetector.Detect(true, @"C:\app", p => p.EndsWith("unins000.exe"), noEnv));
        Assert.Equal(InstallKind.WindowsPortable, InstallDetector.Detect(true, @"C:\app", _ => false, noEnv));
        Assert.Equal(InstallKind.Flatpak, InstallDetector.Detect(false, "/app/lib", p => p == "/.flatpak-info", noEnv));
        Assert.Equal(InstallKind.AppImage, InstallDetector.Detect(false, "/tmp/x", _ => false, k => k == "APPIMAGE" ? "/h/a.AppImage" : null));
        Assert.Equal(InstallKind.Deb, InstallDetector.Detect(false, "/usr/lib/vaulttube", p => p == "/usr/lib/vaulttube/.package-deb", noEnv));
        Assert.Equal(InstallKind.Rpm, InstallDetector.Detect(false, "/usr/lib/vaulttube", p => p == "/usr/bin/rpm", noEnv));
        Assert.Equal(InstallKind.Unknown, InstallDetector.Detect(false, "/home/me/build", _ => false, noEnv));
    }

    [Fact]
    public void InstallCommandsAreBuilt()
    {
        Assert.Equal("pkexec", UpdateInstaller.CommandFor(InstallKind.Deb, "/t/a.deb", false)!.Program);
        Assert.Equal("dnf", UpdateInstaller.CommandFor(InstallKind.Rpm, "/t/a.rpm", true)!.Arguments[0]);
        Assert.Equal("rpm", UpdateInstaller.CommandFor(InstallKind.Rpm, "/t/a.rpm", false)!.Arguments[0]);
        Assert.Contains("/SILENT", UpdateInstaller.CommandFor(InstallKind.WindowsInstaller, "s.exe", false)!.Arguments);
        Assert.Null(UpdateInstaller.CommandFor(InstallKind.AppImage, "x", false));
        Assert.Null(UpdateInstaller.CommandFor(InstallKind.Flatpak, "x", false));
    }

    private const string DevJson = @"{""tag_name"":""dev"",""prerelease"":true,""draft"":false,""body"":""version: 0.17.0.123\ncommit: abc"",
      ""assets"":[{""name"":""vaulttube_0.17.0.123_amd64.deb"",""browser_download_url"":""https://github.com/or8it-dev/VaultTube/releases/download/dev/vaulttube_0.17.0.123_amd64.deb"",""size"":10}]}";

    [Fact]
    public void DevReleaseVersionComesFromItsText()
    {
        var r = Checker.ParseDevRelease(DevJson)!;
        Assert.Equal(new Version(0, 17, 0, 123), r.Version);
        Assert.Single(r.Assets);
        Assert.Null(Checker.ParseDevRelease(DevJson.Replace("version: ", "nothing: ")));
        Assert.Null(Checker.ParseRelease(DevJson)); // a prerelease is never a stable update
    }

    [Fact]
    public async Task DevChannelComparesBuildNumbers()
    {
        var checker = new UpdateChecker(new HttpClient(new Stub(DevJson)));
        Assert.NotNull(await checker.CheckAsync(new Version(0, 17, 0), InstallKind.Deb, UpdateChannel.Dev));        // release -> newer dev build
        Assert.NotNull(await checker.CheckAsync(new Version(0, 17, 0, 100), InstallKind.Deb, UpdateChannel.Dev));
        Assert.Null(await checker.CheckAsync(new Version(0, 17, 0, 123), InstallKind.Deb, UpdateChannel.Dev));
        Assert.Null(await checker.CheckAsync(new Version(0, 17, 1, 0), InstallKind.Deb, UpdateChannel.Dev));        // a newer release beats an older dev build
    }

    [Fact]
    public void VersionsAreFormattedAndChannelsParsed()
    {
        Assert.Equal("0.17.0", AppInfo.Format(new Version(0, 17, 0, 0)));
        Assert.Equal("0.17.0 dev build 123", AppInfo.Format(new Version(0, 17, 0, 123)));
        Assert.Equal(UpdateChannel.Dev, AppInfo.ParseChannel("DEV"));
        Assert.Equal(UpdateChannel.Stable, AppInfo.ParseChannel(null));
        Assert.Equal(UpdateChannel.Stable, AppInfo.ParseChannel("nightly"));
        Assert.True(new Version(0, 17, 0, 5) > new Version(0, 17, 0, 0));
    }

    [Fact]
    public async Task OfferOnlyWhenNewer()
    {
        var checker = new UpdateChecker(new HttpClient(new Stub(ReleaseJson)));
        Assert.NotNull(await checker.CheckAsync(new Version(0, 16, 0), InstallKind.Deb));
        Assert.Null(await checker.CheckAsync(new Version(0, 17, 0), InstallKind.Deb));
        var none = new UpdateChecker(new HttpClient(new Stub(null)));
        Assert.Null(await none.CheckAsync(new Version(0, 1, 0), InstallKind.Deb));
    }

    private sealed class Stub(string? body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(body is null
                ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
                : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}

public class ThemeTests
{
    private static IEnumerable<AppTheme> Themes => ThemeCatalog.All;

    [Fact]
    public void HasAtLeastTenThemesWithBothDarkAndLight()
    {
        Assert.True(ThemeCatalog.All.Count >= 10);
        Assert.Contains(ThemeCatalog.All, t => t.IsLight);
        Assert.Contains(ThemeCatalog.All, t => !t.IsLight);
    }

    [Fact]
    public void IdsAndNamesAreUnique()
    {
        Assert.Equal(ThemeCatalog.All.Count, ThemeCatalog.All.Select(t => t.Id).Distinct().Count());
        Assert.Equal(ThemeCatalog.All.Count, ThemeCatalog.All.Select(t => t.Name).Distinct().Count());
    }

    [Fact]
    public void EveryColourIsAValidHexValue()
    {
        foreach (var t in Themes)
        foreach (var hex in new[] { t.Blue, t.Highlight, t.Grey1, t.Grey2, t.Grey3, t.Deep, t.WindowTop,
                     t.WindowBottom, t.Text, t.TextSoft, t.TextDim, t.Overlay })
            Assert.True(ColorMath.TryParse(hex, out _), $"{t.Id}: {hex}");
    }

    [Fact]
    public void LightFlagMatchesThePageBackground()
    {
        foreach (var t in Themes)
            Assert.Equal(t.IsLight, ColorMath.Luminance(t.Grey3) > 0.4);
    }

    [Fact]
    public void TextStaysReadable()
    {
        foreach (var t in Themes)
        {
            Assert.True(ColorMath.Contrast(t.Text, t.Grey3) >= 7, $"{t.Id} text on page");
            Assert.True(ColorMath.Contrast(t.Text, t.Grey1) >= 4.5, $"{t.Id} text on hover");
            Assert.True(ColorMath.Contrast(t.Text, t.Deep) >= 7, $"{t.Id} text on popups");
            Assert.True(ColorMath.Contrast(t.TextSoft, t.Grey3) >= 4.5, $"{t.Id} soft text on page");
            Assert.True(ColorMath.Contrast(t.TextSoft, t.Grey2) >= 4.5, $"{t.Id} soft text on cards");
            Assert.True(ColorMath.Contrast(t.TextDim, t.Grey3) >= 4.0, $"{t.Id} dim text on page");
            Assert.True(ColorMath.Contrast(t.TextDim, t.Grey2) >= 3.5, $"{t.Id} dim text on cards");
            Assert.True(ColorMath.Contrast(t.Text, t.WindowTop) >= 7, $"{t.Id} text on window top");
            Assert.True(ColorMath.Contrast(t.Text, t.WindowBottom) >= 7, $"{t.Id} text on window bottom");
        }
    }

    [Fact]
    public void AccentsWorkWithTheirTextAndTheBackground()
    {
        foreach (var t in Themes)
        {
            Assert.True(ColorMath.Contrast(t.OnAccent, t.Blue) >= 4.5, $"{t.Id} text on blue");
            Assert.True(ColorMath.Contrast(t.OnAccent, t.Highlight) >= 3.0, $"{t.Id} text on highlight");
            Assert.True(ColorMath.Contrast(t.Highlight, t.Grey3) >= 3.0, $"{t.Id} highlight on page");
            Assert.True(ColorMath.Contrast("#FFFFFF", t.Overlay) >= 7, $"{t.Id} white on the video bar");
        }
    }

    [Fact]
    public void FindFallsBackToTheDefault()
    {
        Assert.Equal("nord", ThemeCatalog.Find("nord").Id);
        Assert.Equal("nord", ThemeCatalog.Find("  NORD ").Id);
        Assert.Equal(ThemeCatalog.DefaultId, ThemeCatalog.Find("nope").Id);
        Assert.Equal(ThemeCatalog.DefaultId, ThemeCatalog.Find(null).Id);
    }

    [Fact]
    public void ContrastMathMatchesKnownValues()
    {
        Assert.Equal(21.0, ColorMath.Contrast("#000000", "#FFFFFF"), 1);
        Assert.Equal(1.0, ColorMath.Contrast("#336699", "#336699"), 3);
        Assert.False(ColorMath.TryParse("336699", out _));
        Assert.False(ColorMath.TryParse("#33669", out _));
        Assert.False(ColorMath.TryParse("#GG6699", out _));
    }

    [Fact]
    public void SettingsDefaultToTheDefaultTheme() =>
        Assert.Equal(ThemeCatalog.DefaultId, new AppSettings().Theme);
}
