using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class QualityOptionsTests
{
    private static StreamFormat Video(string id, string vcodec, int height, double fps, double tbr) =>
        new()
        {
            FormatId = id,
            Url = "https://example.test/" + id,
            VCodec = vcodec,
            ACodec = "none",
            Height = height,
            Fps = fps,
            Tbr = tbr,
            Protocol = "https"
        };

    private static readonly StreamFormat[] Formats =
    [
        Video("a", "vp09.00.50.08", 2160, 60, 14000),
        Video("b", "av01.0.12M.08", 2160, 60, 9000),
        Video("c", "vp09.00.50.08", 1080, 60, 3000),
        Video("d", "avc1.640028", 1080, 30, 2000),
        Video("e", "vp09.00.50.08", 1080, 30, 1800)
    ];

    [Fact]
    public void ListsOneBestFormatPerResolutionAndFpsHighestFirst()
    {
        var options = FormatSelector.ListVideoOptions(Formats);

        Assert.Equal(new[] { "a", "c", "e" }, options.Select(f => f.FormatId));
    }

    [Fact]
    public void ExplicitCodecRestrictsTheList()
    {
        var options = FormatSelector.ListVideoOptions(Formats, CodecPreference.H264);

        Assert.Equal(new[] { "d" }, options.Select(f => f.FormatId));
    }

    [Fact]
    public void MaxHeightHidesTallerOptions()
    {
        var options = FormatSelector.ListVideoOptions(Formats, CodecPreference.Auto, maxHeight: 1080);

        Assert.Equal(new[] { "c", "e" }, options.Select(f => f.FormatId));
    }

    [Fact]
    public void AutoOptionHasNoFormatAndShowsItsLabel()
    {
        Assert.Null(QualityOption.Auto.Format);
        Assert.Equal("Best available", QualityOption.Auto.ToString());
    }
}
