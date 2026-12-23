using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class DisplayFormatTests
{
    [Theory]
    [InlineData(0d, "0:00")]
    [InlineData(65d, "1:05")]
    [InlineData(600d, "10:00")]
    [InlineData(3725d, "1:02:05")]
    [InlineData(36000d, "10:00:00")]
    public void FormatsDurations(double seconds, string expected)
    {
        Assert.Equal(expected, DisplayFormat.Duration(seconds));
    }

    [Fact]
    public void MissingOrNegativeDurationIsEmpty()
    {
        Assert.Equal("", DisplayFormat.Duration(null));
        Assert.Equal("", DisplayFormat.Duration(-5));
    }

    [Theory]
    [InlineData(0L, "0 views")]
    [InlineData(999L, "999 views")]
    [InlineData(1234L, "1.2K views")]
    [InlineData(1_500_000L, "1.5M views")]
    [InlineData(2_000_000_000L, "2B views")]
    public void FormatsViewCounts(long count, string expected)
    {
        Assert.Equal(expected, DisplayFormat.Views(count));
    }

    [Fact]
    public void MissingViewCountIsEmpty()
    {
        Assert.Equal("", DisplayFormat.Views(null));
    }

    [Fact]
    public void JoinSkipsEmptyParts()
    {
        Assert.Equal("Chan  ·  1:05", DisplayFormat.Join("Chan", "", null, "1:05"));
        Assert.Equal("", DisplayFormat.Join(null, ""));
    }
}
