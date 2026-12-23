using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class PlaybackTests
{
    private const string WebAgent = "Mozilla/5.0 (X11; Linux x86_64) Chrome/130";
    private const string VisionAgent = "com.google.ios.youtube/20.10 (visionOS)";

    private static StreamFormat Video(string id, string agent, int height = 1440, params (string Name, string Value)[] extra)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["User-Agent"] = agent };
        foreach (var (name, value) in extra) headers[name] = value;

        return new StreamFormat
        {
            FormatId = id,
            Url = "https://example.test/" + id,
            VCodec = "vp09.00.50.08",
            ACodec = "none",
            Height = height,
            Fps = 60,
            Tbr = 9000,
            Protocol = "https",
            HttpHeaders = headers
        };
    }

    private static StreamFormat Audio(string id, string agent, double tbr) =>
        new()
        {
            FormatId = id,
            Url = "https://example.test/" + id,
            VCodec = "none",
            ACodec = "opus",
            Tbr = tbr,
            Protocol = "https",
            HttpHeaders = new Dictionary<string, string> { ["User-Agent"] = agent }
        };

    private static VideoInfo Info() =>
        new() { Id = "abc123DEF45", Title = "Test", WebpageUrl = "https://www.youtube.com/watch?v=abc123DEF45", UserAgent = WebAgent };

    // ---------------------------------------------------------------- audio matching the video's client

    [Fact]
    public void AudioFromTheSameClientIsPreferredEvenWhenLowerBitrate()
    {
        var video = Video("308", VisionAgent);
        var formats = new[]
        {
            Audio("web-high", WebAgent, 160),
            Audio("vision-low", VisionAgent, 128)
        };

        Assert.Equal("vision-low", FormatSelector.PickAudio(formats, video)!.FormatId);
    }

    [Fact]
    public void AudioFallsBackToTheBestWhenNoClientMatches()
    {
        var video = Video("308", VisionAgent);
        var formats = new[]
        {
            Audio("a", WebAgent, 128),
            Audio("b", WebAgent, 160)
        };

        Assert.Equal("b", FormatSelector.PickAudio(formats, video)!.FormatId);
    }

    [Fact]
    public void AudioPickIsUnchangedWithoutAVideoToMatch()
    {
        var formats = new[]
        {
            Audio("a", WebAgent, 128),
            Audio("b", VisionAgent, 160)
        };

        Assert.Equal("b", FormatSelector.PickAudio(formats)!.FormatId);
    }

    // ---------------------------------------------------------------- request building

    [Fact]
    public void RequestUsesTheVideoStreamsOwnUserAgentNotTheVideoLevelOne()
    {
        var video = Video("308", VisionAgent);
        var request = PlaybackPlanner.BuildRequest(Info(), video, Audio("251", VisionAgent, 128), null)!;

        Assert.Equal(VisionAgent, request.UserAgent);
        Assert.Equal("https://example.test/308", request.VideoUrl);
        Assert.Equal("https://example.test/251", request.AudioUrl);
    }

    [Fact]
    public void RequestFallsBackToTheVideoLevelUserAgent()
    {
        var video = Video("308", WebAgent) with { HttpHeaders = null };
        var request = PlaybackPlanner.BuildRequest(Info(), video, null, null)!;

        Assert.Equal(WebAgent, request.UserAgent);
    }

    [Fact]
    public void RequestUsesTheCombinedStreamWhenThereIsNoVideoOnlyStream()
    {
        var combined = new StreamFormat
        {
            FormatId = "18",
            Url = "https://example.test/18",
            VCodec = "avc1",
            ACodec = "mp4a",
            Protocol = "https"
        };

        var request = PlaybackPlanner.BuildRequest(Info(), null, null, combined)!;

        Assert.Equal("https://example.test/18", request.VideoUrl);
        Assert.Null(request.AudioUrl);
        Assert.Equal(WebAgent, request.UserAgent);
    }

    [Fact]
    public void RequestIsNullWhenNothingIsPlayable()
    {
        Assert.Null(PlaybackPlanner.BuildRequest(Info(), null, null, null));
    }

    [Fact]
    public void HeadersSkipUnsafeOnesAndLetTheVideoWin()
    {
        var video = Video("308", WebAgent, 1440,
            ("Accept", "video-accept"),
            ("Accept-Encoding", "gzip"),
            ("Host", "evil.test"),
            ("X-Bad", "line\r\nbreak"));
        var audio = Audio("251", WebAgent, 128) with
        {
            HttpHeaders = new Dictionary<string, string>
            {
                ["User-Agent"] = WebAgent,
                ["Accept"] = "audio-accept",
                ["Sec-Fetch-Mode"] = "navigate"
            }
        };

        var headers = PlaybackPlanner.MergeHeaders(video, audio);

        Assert.Equal(
            new[] { "Accept: video-accept", "Sec-Fetch-Mode: navigate" },
            headers.Select(h => $"{h.Key}: {h.Value}"));
    }

    // ---------------------------------------------------------------- yt-dlp fallback

    [Fact]
    public void FallbackFormatKeepsTheChosenStreamsFirst()
    {
        var format = PlaybackPlanner.FallbackFormat(Video("308", WebAgent), Audio("251", WebAgent, 128), null);

        Assert.Equal("308+251/bestvideo+bestaudio/best", format);
    }

    [Fact]
    public void FallbackFormatAppliesTheHeightCap()
    {
        var format = PlaybackPlanner.FallbackFormat(null, null, 1080);

        Assert.Equal("bestvideo[height<=?1080]+bestaudio/best[height<=?1080]", format);
    }

    [Fact]
    public void FallbackFormatIgnoresFormatIdsWithUnsafeCharacters()
    {
        var format = PlaybackPlanner.FallbackFormat(Video("a/b+c", WebAgent), null, null);

        Assert.Equal("bestvideo+bestaudio/best", format);
    }

    [Fact]
    public void FallbackUsesTheCanonicalWatchUrl()
    {
        var request = PlaybackPlanner.BuildFallback(Info(), null, null, null, "/usr/bin/yt-dlp");

        Assert.Equal("https://www.youtube.com/watch?v=abc123DEF45", request.PageUrl);
        Assert.Equal("/usr/bin/yt-dlp", request.YtDlpPath);
    }

    // ---------------------------------------------------------------- mpv arguments and exit codes

    [Fact]
    public void MpvArgumentsCarryHeadersAsSeparateAppendOptions()
    {
        var request = new PlaybackRequest(
            "https://example.test/v", "https://example.test/a", "T", "UA/1.0",
            [new("Accept", "text/html, application/json"), new("Sec-Fetch-Mode", "navigate")]);

        var args = MpvPlayerService.BuildArguments(request, SmoothnessMode.Off);

        Assert.Contains("--http-header-fields-append=Accept: text/html, application/json", args);
        Assert.Contains("--http-header-fields-append=Sec-Fetch-Mode: navigate", args);
        Assert.Contains("--ytdl=no", args);
    }

    [Fact]
    public void FallbackArgumentsEnableTheYtdlHookWithTheChosenFormat()
    {
        var request = new YtdlFallbackRequest(
            "https://www.youtube.com/watch?v=abc123DEF45", "308+251/best", "T", "/opt/tools/yt-dlp");

        var args = MpvPlayerService.BuildFallbackArguments(request, SmoothnessMode.Smooth);

        Assert.Contains("--ytdl=yes", args);
        Assert.Contains("--ytdl-format=308+251/best", args);
        Assert.Contains("--script-opts=ytdl_hook-ytdl_path=/opt/tools/yt-dlp", args);
        Assert.Contains("--interpolation=yes", args);
        Assert.Equal("--", args[^2]);
        Assert.Equal("https://www.youtube.com/watch?v=abc123DEF45", args[^1]);
    }

    [Theory]
    [InlineData("yt-dlp")]
    [InlineData("/opt/a,b/yt-dlp")]
    [InlineData("/opt/a=b/yt-dlp")]
    public void FallbackSkipsYtDlpPathsThatCannotBePassedSafely(string path)
    {
        var request = new YtdlFallbackRequest("https://example.test/", "best", "T", path);

        var args = MpvPlayerService.BuildFallbackArguments(request, SmoothnessMode.Off);

        Assert.False(args.Any(a => a.StartsWith("--script-opts")));
    }

    [Theory]
    [InlineData(0, false, PlaybackOutcome.Finished)]
    [InlineData(2, false, PlaybackOutcome.LoadFailed)]
    [InlineData(3, false, PlaybackOutcome.LoadFailed)]
    [InlineData(1, false, PlaybackOutcome.Failed)]
    [InlineData(137, false, PlaybackOutcome.Failed)]
    [InlineData(137, true, PlaybackOutcome.Stopped)]
    [InlineData(0, true, PlaybackOutcome.Stopped)]
    public void ClassifiesMpvExitCodes(int exitCode, bool stopRequested, PlaybackOutcome expected)
    {
        Assert.Equal(expected, MpvPlayerService.Classify(exitCode, stopRequested).Outcome);
    }

    // ---------------------------------------------------------------- parsing per-stream headers

    [Fact]
    public void ParsesPerFormatHeadersFromYtDlpJson()
    {
        const string json = """
        {
          "id": "abc123DEF45", "title": "T", "webpage_url": "https://www.youtube.com/watch?v=abc123DEF45",
          "http_headers": { "User-Agent": "RootAgent" },
          "formats": [
            { "format_id": "308", "url": "https://example.test/v", "vcodec": "vp09", "acodec": "none",
              "http_headers": { "User-Agent": "VisionAgent", "Accept": "*/*", "Odd": 5 } },
            { "format_id": "251", "url": "https://example.test/a", "vcodec": "none", "acodec": "opus" }
          ]
        }
        """;

        var info = YtDlpService.ParseVideoInfo(json);

        Assert.Equal("RootAgent", info.UserAgent);
        Assert.Equal("VisionAgent", info.Formats[0].UserAgent);
        Assert.Equal("*/*", info.Formats[0].HttpHeaders!["accept"]);
        Assert.Equal(2, info.Formats[0].HttpHeaders!.Count);
        Assert.Null(info.Formats[1].HttpHeaders);
    }
}
