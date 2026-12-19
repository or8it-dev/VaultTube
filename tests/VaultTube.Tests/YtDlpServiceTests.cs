using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class YtDlpServiceTests
{
    private const string SampleJson = """
    {
      "id": "abc123DEF45",
      "title": "Sample video",
      "webpage_url": "https://www.youtube.com/watch?v=abc123DEF45",
      "channel": "Sample channel",
      "channel_id": "UC123",
      "duration": 212.0,
      "thumbnail": "https://example.test/thumb.jpg",
      "http_headers": { "User-Agent": "TestAgent/1.0" },
      "formats": [
        { "format_id": "sb0", "ext": "mhtml", "vcodec": "none", "acodec": "none", "format_note": "storyboard" },
        { "format_id": "251", "url": "https://example.test/a", "ext": "webm", "protocol": "https",
          "vcodec": "none", "acodec": "opus", "tbr": 130.5 },
        { "format_id": "315", "url": "https://example.test/v", "ext": "webm", "protocol": "https",
          "vcodec": "vp09.00.50.08", "acodec": "none", "width": 3840, "height": 2160, "fps": 60, "tbr": 14000.2 }
      ]
    }
    """;

    [Fact]
    public void ParsesVideoMetadataAndFormats()
    {
        var info = YtDlpService.ParseVideoInfo(SampleJson);

        Assert.Equal("abc123DEF45", info.Id);
        Assert.Equal("Sample video", info.Title);
        Assert.Equal("Sample channel", info.Channel);
        Assert.Equal("TestAgent/1.0", info.UserAgent);
        Assert.Equal(3, info.Formats.Count);
    }

    [Fact]
    public void ParsedFormatsFeedTheSelector()
    {
        var info = YtDlpService.ParseVideoInfo(SampleJson);

        var video = FormatSelector.PickVideo(info.Formats);
        var audio = FormatSelector.PickAudio(info.Formats);

        Assert.Equal("315", video!.FormatId);
        Assert.Equal(VideoCodec.Vp9, video.Codec);
        Assert.Equal(60.0, video.Fps);
        Assert.Equal("251", audio!.FormatId);
    }

    [Fact]
    public void BareVideoIdBecomesWatchUrl()
    {
        Assert.Equal("https://www.youtube.com/watch?v=abc123DEF45", YtDlpService.NormalizeUrl("abc123DEF45"));
    }

    [Fact]
    public void RejectsNonHttpInput()
    {
        Assert.Throws<ArgumentException>(() => YtDlpService.NormalizeUrl("file:///etc/passwd"));
        Assert.Throws<ArgumentException>(() => YtDlpService.NormalizeUrl("--exec rm -rf"));
        Assert.Throws<ArgumentException>(() => YtDlpService.NormalizeUrl("   "));
    }
}
