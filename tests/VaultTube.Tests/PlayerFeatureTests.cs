using Xunit;
using System.Net;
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
