using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class FormatSelectorTests
{
    private static StreamFormat Video(string id, string vcodec, int height, double fps, double tbr, string protocol = "https") =>
        new()
        {
            FormatId = id,
            Url = "https://example.test/" + id,
            VCodec = vcodec,
            ACodec = "none",
            Height = height,
            Width = height * 16 / 9,
            Fps = fps,
            Tbr = tbr,
            Protocol = protocol
        };

    private static StreamFormat Audio(string id, string acodec, double tbr) =>
        new()
        {
            FormatId = id,
            Url = "https://example.test/" + id,
            VCodec = "none",
            ACodec = acodec,
            Tbr = tbr,
            Protocol = "https"
        };

    [Fact]
    public void PicksHighestResolutionThenHighestFps()
    {
        var formats = new[]
        {
            Video("a", "vp09.00.50.08", 1080, 60, 3000),
            Video("b", "vp09.00.50.08", 2160, 30, 9000),
            Video("c", "vp09.00.50.08", 2160, 60, 14000)
        };

        Assert.Equal("c", FormatSelector.PickVideo(formats)!.FormatId);
    }

    [Fact]
    public void AutoPrefersVp9OverAv1AtSameResolutionAndFps()
    {
        var formats = new[]
        {
            Video("av1", "av01.0.12M.08", 2160, 60, 9000),
            Video("vp9", "vp09.00.50.08", 2160, 60, 14000)
        };

        Assert.Equal("vp9", FormatSelector.PickVideo(formats)!.FormatId);
    }

    [Fact]
    public void ExplicitCodecPreferenceBeatsResolution()
    {
        var formats = new[]
        {
            Video("h264", "avc1.640028", 1080, 60, 4000),
            Video("vp9", "vp09.00.50.08", 2160, 60, 14000)
        };

        Assert.Equal("h264", FormatSelector.PickVideo(formats, CodecPreference.H264)!.FormatId);
    }

    [Fact]
    public void PreferredCodecFallsBackWhenUnavailable()
    {
        var formats = new[] { Video("vp9", "vp09.00.50.08", 2160, 60, 14000) };

        Assert.Equal("vp9", FormatSelector.PickVideo(formats, CodecPreference.Av1)!.FormatId);
    }

    [Fact]
    public void MaxHeightCapsResolution()
    {
        var formats = new[]
        {
            Video("hd", "vp09.00.50.08", 1080, 60, 3000),
            Video("uhd", "vp09.00.50.08", 2160, 60, 14000)
        };

        Assert.Equal("hd", FormatSelector.PickVideo(formats, CodecPreference.Auto, maxHeight: 1080)!.FormatId);
    }

    [Fact]
    public void IgnoresAudioOnlyAndCombinedFormatsForVideoPick()
    {
        var formats = new[]
        {
            Audio("audio", "opus", 130),
            new StreamFormat { FormatId = "combo", Url = "https://example.test/combo", VCodec = "avc1", ACodec = "mp4a", Height = 360, Protocol = "https" }
        };

        Assert.Null(FormatSelector.PickVideo(formats));
        Assert.Equal("combo", FormatSelector.PickCombined(formats)!.FormatId);
    }

    [Fact]
    public void PicksHighestBitrateAudio()
    {
        var formats = new[]
        {
            Audio("low", "opus", 50),
            Audio("high", "opus", 160),
            Audio("mid", "mp4a.40.2", 128)
        };

        Assert.Equal("high", FormatSelector.PickAudio(formats)!.FormatId);
    }

    [Fact]
    public void LabelShowsResolutionFpsAndCodec()
    {
        var format = Video("x", "vp09.00.50.08", 2160, 60, 14000);

        Assert.Equal("2160p60 Vp9 14000kbps", format.Label);
    }
}
