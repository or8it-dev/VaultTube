using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class SearchParsingTests
{
    private const string SampleJson = """
    {
      "_type": "playlist",
      "entries": [
        { "id": "abc123DEF45", "title": "First", "channel": "Chan", "duration": 125, "view_count": 1500000 },
        null,
        { "id": "UCxxxxxxxxxxxxxxxxxxxxxx", "title": "A channel, not a video" },
        { "id": "zzz999YYY88", "title": "Second", "uploader": "Uploader" }
      ]
    }
    """;

    [Fact]
    public void ParsesVideoEntriesAndSkipsNullsAndNonVideos()
    {
        var results = YtDlpService.ParseSearchResults(SampleJson);

        Assert.Equal(2, results.Count);

        Assert.Equal("abc123DEF45", results[0].Id);
        Assert.Equal("First", results[0].Title);
        Assert.Equal("Chan", results[0].Channel);
        Assert.Equal(125.0, results[0].DurationSeconds);
        Assert.Equal(1_500_000L, results[0].ViewCount);

        Assert.Equal("zzz999YYY88", results[1].Id);
        Assert.Equal("Uploader", results[1].Channel);
    }

    [Fact]
    public void ResultBuildsWatchAndThumbnailUrlsFromId()
    {
        var result = YtDlpService.ParseSearchResults(SampleJson)[0];

        Assert.Equal("https://www.youtube.com/watch?v=abc123DEF45", result.Url);
        Assert.Equal("https://i.ytimg.com/vi/abc123DEF45/mqdefault.jpg", result.ThumbnailUrl);
    }

    [Fact]
    public void MissingEntriesGivesEmptyList()
    {
        Assert.Empty(YtDlpService.ParseSearchResults("""{ "_type": "playlist" }"""));
    }

    [Theory]
    [InlineData("https://youtu.be/abc123DEF45", true)]
    [InlineData("https://www.youtube.com/watch?v=abc123DEF45", true)]
    [InlineData("dQw4w9WgXcQ", true)]
    [InlineData("programming", false)]
    [InlineData("lofi hip hop radio", false)]
    [InlineData("", false)]
    public void DecidesBetweenOpeningAndSearching(string text, bool opensDirectly)
    {
        Assert.Equal(opensDirectly, YtDlpService.LooksLikeUrlOrId(text));
    }
}
