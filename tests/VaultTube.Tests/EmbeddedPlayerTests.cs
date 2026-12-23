using VaultTube.Core.Mpv;
using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class EmbeddedPlayerTests
{
    private static string Get(MpvLoad load, string name) =>
        load.Options.Single(o => o.Key == name).Value;

    private static PlaybackRequest Request() => new(
        "https://rr.example/video", "https://rr.example/audio", "My video", "Mozilla/5.0 test",
        [new KeyValuePair<string, string>("Referer", "https://www.youtube.com/")], 90);

    // ---------------------------------------------------------------- translating requests

    [Fact]
    public void StreamsBecomeOptionsPlusTheUrl()
    {
        var load = MpvOptionTranslator.ForStreams(Request());

        Assert.Equal("https://rr.example/video", load.Url);
        Assert.Equal(90, load.StartSeconds);
        Assert.Equal("no", Get(load, "ytdl"));
        Assert.Equal("Mozilla/5.0 test", Get(load, "user-agent"));
        Assert.Equal("Referer: https://www.youtube.com/", Get(load, "http-header-fields-append"));
        Assert.Equal("https://rr.example/audio", Get(load, "audio-files-append"));
    }

    [Fact]
    public void WindowOnlyOptionsAreLeftOut()
    {
        var load = MpvOptionTranslator.ForStreams(Request());
        var names = load.Options.Select(o => o.Key).ToList();

        foreach (var window in new[] { "force-window", "title", "start", "hwdec", "video-sync", "interpolation", "osc" })
            Assert.DoesNotContain(window, names);
    }

    [Fact]
    public void FallbackKeepsTheYtdlOptions()
    {
        var load = MpvOptionTranslator.ForFallback(
            new YtdlFallbackRequest("https://www.youtube.com/watch?v=aaaaaaaaaa1", "308+251/best", "T", "/opt/tools/yt-dlp", 12));

        Assert.Equal("https://www.youtube.com/watch?v=aaaaaaaaaa1", load.Url);
        Assert.Equal("yes", Get(load, "ytdl"));
        Assert.Equal("308+251/best", Get(load, "ytdl-format"));
        Assert.Equal("ytdl_hook-ytdl_path=/opt/tools/yt-dlp", Get(load, "script-opts"));
        Assert.Equal(12, load.StartSeconds);
    }

    [Fact]
    public void ArgumentsWithoutAUrlAreRefused() =>
        Assert.Throws<ArgumentException>(() => MpvOptionTranslator.ToLoad(["--ytdl=no"], null));

    // ---------------------------------------------------------------- the pop-out window style

    [Fact]
    public void PlainStyleAddsNothing()
    {
        var plain = MpvPlayerService.BuildArguments(Request(), SmoothnessMode.Off);
        var explicitPlain = MpvPlayerService.BuildArguments(Request(), SmoothnessMode.Off, MpvWindowStyle.Plain);

        Assert.Equal(string.Join("\n", plain), string.Join("\n", explicitPlain));
        Assert.False(plain.Any(a => a.StartsWith("--osd-")));
    }

    [Fact]
    public void VaultTubeStyleAddsAFewOptionsBeforeTheUrl()
    {
        var args = MpvPlayerService.BuildArguments(Request(), SmoothnessMode.Off, MpvWindowStyle.VaultTube).ToList();

        Assert.Contains("--force-media-title=My video", args);
        Assert.Contains("--osd-playing-msg=${media-title}", args);
        Assert.Contains("--autofit=70%x70%", args);
        Assert.Equal("--", args[^2]);
        Assert.Equal("https://rr.example/video", args[^1]);
        Assert.True(args.IndexOf("--force-media-title=My video") < args.IndexOf("--"));
    }

    [Fact]
    public void StyleDoesNotClobberTheYtdlPathInTheFallback()
    {
        var args = MpvPlayerService.BuildFallbackArguments(
            new YtdlFallbackRequest("https://p", "best", "T", "/opt/tools/yt-dlp"), SmoothnessMode.Off, MpvWindowStyle.VaultTube).ToList();

        var ytdl = args.IndexOf("--script-opts=ytdl_hook-ytdl_path=/opt/tools/yt-dlp");
        var osc = args.IndexOf("--script-opts-append=osc-hidetimeout=2000");
        Assert.True(ytdl >= 0 && osc > ytdl); // appended after, so it adds to the list instead of replacing it
    }

    [Fact]
    public void ControlCharactersNeverReachTheTitleOption()
    {
        var request = Request() with { Title = "Bad\nTitle\u0007" };
        var args = MpvPlayerService.BuildArguments(request, SmoothnessMode.Off, MpvWindowStyle.VaultTube);

        Assert.Contains("--force-media-title=BadTitle", args);
    }

    // ---------------------------------------------------------------- the real libmpv, without a window

    private static bool LibMpvMissing => !File.Exists("/lib/x86_64-linux-gnu/libmpv.so.2") &&
                                         !File.Exists("/usr/lib64/libmpv.so.2") && !File.Exists("/usr/lib/libmpv.so.2");

    [Fact]
    public async Task PlaysARequestBuiltFromStreams()
    {
        if (!OperatingSystem.IsLinux() || LibMpvMissing) return;

        var request = new PlaybackRequest(
            "av://lavfi:testsrc=duration=1:size=64x64:rate=25", null, "T", "VaultTube test agent",
            [new KeyValuePair<string, string>("X-Test", "1")]);

        using var engine = new MpvEngine("no", 100, headless: true);
        var result = await engine.LoadAsync(MpvOptionTranslator.ForStreams(request)).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(PlaybackOutcome.Finished, result.Outcome);
    }

    [Fact]
    public async Task OptionsFromOneVideoDoNotLeakIntoTheNext()
    {
        if (!OperatingSystem.IsLinux() || LibMpvMissing) return;

        using var engine = new MpvEngine("no", 100, headless: true);

        var first = new PlaybackRequest(
            "av://lavfi:testsrc=duration=0.5:size=64x64:rate=25", null, "A", "first agent",
            [new KeyValuePair<string, string>("X-One", "1")]);
        var second = new PlaybackRequest("av://lavfi:testsrc=duration=0.5:size=64x64:rate=25", null, "B", null);

        Assert.Equal(PlaybackOutcome.Finished,
            (await engine.LoadAsync(MpvOptionTranslator.ForStreams(first)).WaitAsync(TimeSpan.FromSeconds(20))).Outcome);
        Assert.Equal(PlaybackOutcome.Finished,
            (await engine.LoadAsync(MpvOptionTranslator.ForStreams(second)).WaitAsync(TimeSpan.FromSeconds(20))).Outcome);
    }
}

public class PlayerLogTests
{
    [Fact]
    public void WritesTimestampedLinesAndCreatesTheFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vt-log-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "sub", "player.log");
        try
        {
            PlayerLog.Write("first line", path);
            PlayerLog.Write("second line", path);

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);
            Assert.Contains("first line", lines[0]);
            Assert.Contains("second line", lines[1]);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void NeverThrowsEvenForAnImpossiblePath() => PlayerLog.Write("x", "/proc/definitely/not/writable/player.log");
}
