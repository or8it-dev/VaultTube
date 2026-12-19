using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class MpvArgumentsTests
{
    private static readonly PlaybackRequest Request =
        new("https://example.test/v", "https://example.test/a", "My video", "TestAgent/1.0");

    [Fact]
    public void OffDoesNotEnableInterpolation()
    {
        var args = MpvPlayerService.BuildArguments(Request, SmoothnessMode.Off);

        Assert.DoesNotContain("--interpolation=yes", args);
        Assert.DoesNotContain("--video-sync=display-resample", args);
    }

    [Theory]
    [InlineData(SmoothnessMode.Smooth)]
    [InlineData(SmoothnessMode.Motion)]
    public void SmoothAndMotionEnableDisplayResampleInterpolation(SmoothnessMode mode)
    {
        var args = MpvPlayerService.BuildArguments(Request, mode);

        Assert.Contains("--interpolation=yes", args);
        Assert.Contains("--video-sync=display-resample", args);
    }

    [Fact]
    public void PassesAudioFileUserAgentAndUrlLast()
    {
        var args = MpvPlayerService.BuildArguments(Request, SmoothnessMode.Off);

        Assert.Contains("--audio-file=https://example.test/a", args);
        Assert.Contains("--user-agent=TestAgent/1.0", args);
        Assert.Equal("--", args[^2]);
        Assert.Equal("https://example.test/v", args[^1]);
    }
}
