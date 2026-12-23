using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class LanguageTests
{
    private static StreamFormat Audio(string id, string? language, string? note, double tbr) => new()
    {
        FormatId = id,
        Url = "https://a/" + id,
        VCodec = "none",
        ACodec = "opus",
        Tbr = tbr,
        Language = language,
        FormatNote = note
    };

    // A video with an original English track and two auto-dubbed tracks; the dubs have the highest bitrate.
    private static List<StreamFormat> DubbedVideo() =>
    [
        Audio("en", "en-US", "English (US), original (default), medium", 130),
        Audio("es", "es-US", "Spanish (US), medium", 160),
        Audio("de", "de", "German, medium", 150),
        Audio("es-low", "es-US", "Spanish (US), low", 50)
    ];

    [Fact]
    public void DefaultsToTheOriginalTrackNotTheHighestBitrateDub()
    {
        Assert.Equal("en", FormatSelector.PickAudio(DubbedVideo())!.FormatId);
    }

    [Fact]
    public void PicksTheRequestedLanguage()
    {
        Assert.Equal("es", FormatSelector.PickAudio(DubbedVideo(), null, "es")!.FormatId);
        Assert.Equal("de", FormatSelector.PickAudio(DubbedVideo(), null, "de")!.FormatId);
    }

    [Fact]
    public void RegionalCodesMatchByTheirMainLanguage()
    {
        Assert.Equal("en", FormatSelector.PickAudio(DubbedVideo(), null, "en-GB")!.FormatId);
        Assert.Equal("es", FormatSelector.PickAudio(DubbedVideo(), null, "ES")!.FormatId);
    }

    [Fact]
    public void FallsBackToTheOriginalWhenTheLanguageIsMissing()
    {
        Assert.Equal("en", FormatSelector.PickAudio(DubbedVideo(), null, "ja")!.FormatId);
    }

    [Fact]
    public void UsesTheDefaultTrackWhenNothingIsMarkedOriginal()
    {
        var formats = new List<StreamFormat>
        {
            Audio("a", "fr", "French, default, medium", 100),
            Audio("b", "en", "English, medium", 200)
        };

        Assert.Equal("a", FormatSelector.PickAudio(formats)!.FormatId);
    }

    [Fact]
    public void VideosWithoutLanguageInfoBehaveAsBefore()
    {
        var formats = new List<StreamFormat>
        {
            Audio("low", null, null, 50),
            Audio("high", null, null, 130)
        };

        Assert.Equal("high", FormatSelector.PickAudio(formats)!.FormatId);
        Assert.Equal("high", FormatSelector.PickAudio(formats, null, "es")!.FormatId);
    }

    [Fact]
    public void AnOriginalTrackInTheWantedLanguageBeatsADub()
    {
        var formats = new List<StreamFormat>
        {
            Audio("orig", "en-US", "English (US), original (default)", 100),
            Audio("dub", "en-GB", "English (UK)", 200)
        };

        Assert.Equal("orig", FormatSelector.PickAudio(formats, null, "en")!.FormatId);
    }

    [Fact]
    public void ListsEachLanguageOnceWithAReadableName()
    {
        var list = FormatSelector.ListAudioLanguages(DubbedVideo());

        Assert.Equal(3, list.Count);
        Assert.Contains("English", list.Select(l => l.Label));
        Assert.Contains("Spanish", list.Select(l => l.Label));
        Assert.Empty(FormatSelector.ListAudioLanguages([Audio("x", null, null, 10)]));
    }

    [Fact]
    public void ParsesTheLanguageFromYtDlpJson()
    {
        var json = """
            { "id": "aaaaaaaaaa1", "title": "T", "formats": [
              { "format_id": "251-0", "url": "https://a", "vcodec": "none", "acodec": "opus", "tbr": 130,
                "language": "en-US", "format_note": "English (US), original (default), medium" } ] }
            """;
        var format = YtDlpService.ParseVideoInfo(json).Formats[0];

        Assert.Equal("en-US", format.Language);
        Assert.True(format.IsOriginalAudio);
        Assert.True(format.IsDefaultAudio);
        Assert.Contains("(en-US)", format.Label);
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("es-US", true)]
    [InlineData("fil", true)]
    [InlineData("", false)]
    [InlineData("english", false)]
    [InlineData("en;rm", false)]
    [InlineData("lang:en", false)]
    public void ValidatesLanguageCodes(string code, bool valid) =>
        Assert.Equal(valid, AudioLanguageOption.IsValidCode(code));

    [Fact]
    public void DownloadsCanPreferALanguage()
    {
        var args = DownloadArguments.Build("u", new DownloadOptions("/dl", AudioLanguage: "es-US"));
        var list = args.ToList();
        var index = list.IndexOf("lang:es");

        Assert.True(index > 0);
        Assert.Equal("-S", list[index - 1]);

        var audioOnly = DownloadArguments.Build("u", new DownloadOptions("/dl", DownloadPreset.AudioOnly, AudioLanguage: "de"));
        Assert.Contains("lang:de", audioOnly);
    }

    [Fact]
    public void DownloadsWithoutALanguageAddNothing()
    {
        var args = DownloadArguments.Build("u", new DownloadOptions("/dl"));
        Assert.False(args.Any(a => a.StartsWith("lang:")));
    }

    [Fact]
    public void BogusLanguageSettingsAreIgnoredByDownloads()
    {
        var args = DownloadArguments.Build("u", new DownloadOptions("/dl", AudioLanguage: "x;rm -rf"));
        Assert.False(args.Any(a => a.StartsWith("lang:")));
    }

    [Fact]
    public void ACommonLanguageListStartsWithOriginal()
    {
        Assert.Null(AudioLanguageOption.Common[0].Code);
        Assert.True(AudioLanguageOption.Common.Skip(1).All(o => AudioLanguageOption.IsValidCode(o.Code)));
    }
}
