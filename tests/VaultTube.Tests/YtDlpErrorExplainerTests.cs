using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class YtDlpErrorExplainerTests
{
    [Theory]
    [InlineData("ERROR: [youtube] abc: Sign in to confirm your age. This video may be inappropriate", "age-restricted")]
    [InlineData("ERROR: [youtube] abc: Private video. Sign in if you've been granted access", "private")]
    [InlineData("ERROR: [youtube] abc: Video unavailable", "unavailable")]
    [InlineData("ERROR: Unable to download: HTTP Error 429: Too Many Requests", "rate-limiting")]
    [InlineData("ERROR: [youtube] abc: Requested format is not available", "None of the requested formats")]
    [InlineData("ERROR: [youtube] abc: Sign in to confirm you're not a bot", "bot check")]
    public void RecognisesCommonFailures(string stderr, string expectedFragment)
    {
        Assert.Contains(expectedFragment, YtDlpErrorExplainer.Explain(stderr), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnknownErrorsShowTheErrorLineAndAnUpdateHint()
    {
        var message = YtDlpErrorExplainer.Explain("WARNING: noise\nERROR: something odd happened\n");

        Assert.Contains("something odd happened", message);
        Assert.Contains("Update yt-dlp", message);
        Assert.DoesNotContain("ERROR:", message);
    }

    [Fact]
    public void EmptyOutputStillGivesAMessage()
    {
        Assert.Contains("failed without an error message", YtDlpErrorExplainer.Explain(""));
        Assert.Contains("failed without an error message", YtDlpErrorExplainer.Explain(null));
    }
}
