using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class SubscriptionTests
{
    private const string ChanA = "UCabcdefghijklmnopqrstuv";
    private const string ChanB = "UCABCDEFGHIJKLMNOPQRSTUV";

    private static string TempFile() =>
        Path.Combine(Directory.CreateTempSubdirectory("vaulttube-test").FullName, "subscriptions.json");

    private static FeedEntry Entry(string videoId, string channelId, int minutesAgo = 0, string? name = "Chan") =>
        new()
        {
            VideoId = videoId,
            Title = "Video " + videoId,
            ChannelId = channelId,
            ChannelName = name,
            Published = DateTimeOffset.UnixEpoch.AddDays(1000).AddMinutes(-minutesAgo)
        };

    // ---------------------------------------------------------------- ids and times

    [Theory]
    [InlineData("UCabcdefghijklmnopqrstuv", true)]
    [InlineData("UCabcdefghijklmnopqrstu", false)]
    [InlineData("UCabcdefghijklmnopqrstuvw", false)]
    [InlineData("XXabcdefghijklmnopqrstuv", false)]
    [InlineData("", false)]
    public void RecognisesChannelIds(string text, bool expected)
    {
        Assert.Equal(expected, YouTubeIds.IsChannelId(text));
    }

    [Fact]
    public void RelativeTimeUsesTheRightUnit()
    {
        var now = DateTimeOffset.UnixEpoch.AddYears(40);

        Assert.Equal("just now", DisplayFormat.RelativeTime(now.AddSeconds(-10), now));
        Assert.Equal("1 minute ago", DisplayFormat.RelativeTime(now.AddMinutes(-1), now));
        Assert.Equal("5 minutes ago", DisplayFormat.RelativeTime(now.AddMinutes(-5), now));
        Assert.Equal("1 hour ago", DisplayFormat.RelativeTime(now.AddHours(-1), now));
        Assert.Equal("3 hours ago", DisplayFormat.RelativeTime(now.AddHours(-3), now));
        Assert.Equal("2 days ago", DisplayFormat.RelativeTime(now.AddDays(-2), now));
        Assert.Equal("3 weeks ago", DisplayFormat.RelativeTime(now.AddDays(-21), now));
        Assert.Equal("4 months ago", DisplayFormat.RelativeTime(now.AddDays(-125), now));
        Assert.Equal("2 years ago", DisplayFormat.RelativeTime(now.AddDays(-800), now));
        Assert.Equal("", DisplayFormat.RelativeTime(null, now));
    }

    // ---------------------------------------------------------------- channel input

    [Fact]
    public void ChannelIdIsUsedDirectly()
    {
        var lookup = ChannelInput.Parse(ChanA)!;

        Assert.Equal(ChanA, lookup.ChannelId);
        Assert.Null(lookup.ResolveUrl);
    }

    [Theory]
    [InlineData("@somechannel", "https://www.youtube.com/@somechannel/videos")]
    [InlineData("https://www.youtube.com/@SomeChannel", "https://www.youtube.com/@SomeChannel/videos")]
    [InlineData("https://youtube.com/@some.channel/videos", "https://www.youtube.com/@some.channel/videos")]
    [InlineData("https://www.youtube.com/c/OldStyleName", "https://www.youtube.com/c/OldStyleName/videos")]
    [InlineData("https://www.youtube.com/user/legacyuser", "https://www.youtube.com/user/legacyuser/videos")]
    public void HandlesAndCustomUrlsNeedALookup(string input, string expectedUrl)
    {
        var lookup = ChannelInput.Parse(input)!;

        Assert.Null(lookup.ChannelId);
        Assert.Equal(expectedUrl, lookup.ResolveUrl);
    }

    [Fact]
    public void ChannelUrlsContainTheId()
    {
        var lookup = ChannelInput.Parse($"https://www.youtube.com/channel/{ChanA}/videos")!;

        Assert.Equal(ChanA, lookup.ChannelId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("hello")]
    [InlineData("@x")]
    [InlineData("https://evil.example/@somechannel")]
    [InlineData("https://youtube.com.evil.example/@somechannel")]
    [InlineData("file:///etc/passwd")]
    [InlineData("--exec rm")]
    [InlineData("https://www.youtube.com/watch?v=abc123DEF45")]
    [InlineData("https://www.youtube.com/channel/notanid")]
    [InlineData("https://www.youtube.com/c/bad name!")]
    public void RejectsAnythingThatIsNotAYouTubeChannel(string input)
    {
        Assert.Null(ChannelInput.Parse(input));
    }

    [Fact]
    public void ParsesChannelInfoFromYtDlpJson()
    {
        var json = $$"""{ "channel_id": "{{ChanA}}", "channel": "My Channel", "uploader": "Other", "entries": [] }""";

        var info = YtDlpService.ParseChannelInfo(json)!;

        Assert.Equal(ChanA, info.Id);
        Assert.Equal("My Channel", info.Name);
        Assert.Null(YtDlpService.ParseChannelInfo("""{ "channel": "No id" }"""));
        Assert.Null(YtDlpService.ParseChannelInfo("""{ "channel_id": "bogus" }"""));
    }

    // ---------------------------------------------------------------- Takeout CSV

    [Fact]
    public void ImportsGoogleTakeoutSubscriptions()
    {
        var csv = "\uFEFFChannel ID,Channel URL,Channel title\r\n" +
                  $"{ChanA},http://www.youtube.com/channel/{ChanA},Plain Name\r\n" +
                  $"{ChanB},http://www.youtube.com/channel/{ChanB},\"Quoted, Name \"\"Q\"\"\"\r\n" +
                  $"{ChanA},http://www.youtube.com/channel/{ChanA},Duplicate\r\n" +
                  "not-an-id,http://example.test,Ignored\r\n" +
                  "\r\n";

        var channels = TakeoutCsv.Parse(csv);

        Assert.Equal(2, channels.Count);
        Assert.Equal((ChanA, "Plain Name"), channels[0]);
        Assert.Equal((ChanB, "Quoted, Name \"Q\""), channels[1]);
    }

    [Fact]
    public void TakeoutWithoutAHeaderOrTitleStillWorks()
    {
        var channels = TakeoutCsv.Parse(ChanA + "\n");

        Assert.Equal((ChanA, ChanA), channels.Single());
        Assert.Empty(TakeoutCsv.Parse(""));
    }

    // ---------------------------------------------------------------- feed parsing

    private static readonly string SampleFeed = $$"""
    <?xml version="1.0" encoding="UTF-8"?>
    <feed xmlns:yt="http://www.youtube.com/xml/schemas/2015" xmlns:media="http://search.yahoo.com/mrss/" xmlns="http://www.w3.org/2005/Atom">
      <id>yt:channel:{{ChanA}}</id>
      <yt:channelId>{{ChanA}}</yt:channelId>
      <title>Some Channel</title>
      <author><name>Some Channel</name><uri>https://www.youtube.com/channel/{{ChanA}}</uri></author>
      <published>2015-01-01T00:00:00+00:00</published>
      <entry>
        <id>yt:video:abc123DEF45</id>
        <yt:videoId>abc123DEF45</yt:videoId>
        <yt:channelId>{{ChanA}}</yt:channelId>
        <title>First &amp; best</title>
        <published>2026-12-18T10:30:00+00:00</published>
        <author><name>Some Channel</name></author>
      </entry>
      <entry>
        <yt:videoId>not a video id</yt:videoId>
        <title>Broken</title>
      </entry>
      <entry>
        <yt:videoId>zzz999YYY88</yt:videoId>
        <title>Second</title>
        <published>garbage</published>
      </entry>
    </feed>
    """;

    [Fact]
    public void ParsesAChannelFeed()
    {
        var entries = FeedParser.Parse(SampleFeed);

        Assert.Equal(2, entries.Count);

        Assert.Equal("abc123DEF45", entries[0].VideoId);
        Assert.Equal("First & best", entries[0].Title);
        Assert.Equal("Some Channel", entries[0].ChannelName);
        Assert.Equal(ChanA, entries[0].ChannelId);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 10, 30, 0, TimeSpan.Zero), entries[0].Published);

        Assert.Equal("zzz999YYY88", entries[1].VideoId);
        Assert.Equal("Some Channel", entries[1].ChannelName); // falls back to the feed's author
        Assert.Null(entries[1].Published);
    }

    [Fact]
    public void FeedEntryConvertsToASearchResult()
    {
        var result = FeedParser.Parse(SampleFeed)[0].ToSearchResult();

        Assert.Equal("abc123DEF45", result.Id);
        Assert.Equal("Some Channel", result.Channel);
        Assert.Equal("https://www.youtube.com/watch?v=abc123DEF45", result.Url);
    }

    [Fact]
    public void RejectsFeedsWithADoctype()
    {
        const string hostile = """<?xml version="1.0"?><!DOCTYPE feed [<!ENTITY x "boom">]><feed xmlns="http://www.w3.org/2005/Atom"/>""";

        Assert.Throws<System.Xml.XmlException>(() => FeedParser.Parse(hostile));
    }

    // ---------------------------------------------------------------- store

    [Fact]
    public void StorePersistsChannelsNotifyFlagsAndSeenVideos()
    {
        var path = TempFile();
        var store = new SubscriptionStore(path);

        Assert.True(store.Add(ChanA, "Alpha"));
        Assert.True(store.Add(ChanB, "Beta"));
        store.SetNotify(ChanB, false);
        store.RecordSeen(ChanA, ["v1", "v2"]);

        var reloaded = new SubscriptionStore(path);

        Assert.Equal(new[] { "Alpha", "Beta" }, reloaded.Channels.Select(c => c.Name));
        Assert.True(reloaded.Channels[0].Notify);
        Assert.False(reloaded.Channels[1].Notify);
        Assert.True(reloaded.IsSubscribed(ChanA));
    }

    [Fact]
    public void StoreRejectsDuplicatesAndInvalidIds()
    {
        var store = new SubscriptionStore(TempFile());

        Assert.True(store.Add(ChanA, "Alpha"));
        Assert.False(store.Add(ChanA, "Alpha again"));
        Assert.False(store.Add("bogus", "Nope"));
        Assert.Single(store.Channels);
    }

    [Fact]
    public void StoreReplacesAPlaceholderNameWhenARealOneArrives()
    {
        var store = new SubscriptionStore(TempFile());

        store.Add(ChanA, ChanA);
        store.Add(ChanA, "Real Name");

        Assert.Equal("Real Name", store.Channels.Single().Name);
    }

    [Fact]
    public void StoreAddRangeCountsOnlyNewChannels()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "Alpha");

        var added = store.AddRange([(ChanA, "Alpha"), (ChanB, "Beta"), ("bogus", "Nope")]);

        Assert.Equal(1, added);
        Assert.Equal(2, store.Channels.Count);
    }

    [Fact]
    public void RemovingAChannelForgetsItsSeenVideos()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "Alpha");
        store.RecordSeen(ChanA, ["v1"]);

        Assert.True(store.Remove(ChanA));

        Assert.False(store.Remove(ChanA));
        Assert.False(store.HasSeen(ChanA));
        Assert.Empty(store.Channels);
    }

    [Fact]
    public void SeenListKeepsNewestFirstAndIsCapped()
    {
        var store = new SubscriptionStore(TempFile());

        store.RecordSeen(ChanA, Enumerable.Range(0, 150).Select(i => $"old{i}"));
        store.RecordSeen(ChanA, ["new1"]);

        var seen = store.GetSeen(ChanA);
        Assert.Equal(100, seen.Count);
        Assert.Contains("new1", seen);
    }

    [Fact]
    public void RecordingNothingStillMarksTheChannelAsPolled()
    {
        var store = new SubscriptionStore(TempFile());

        Assert.False(store.HasSeen(ChanA));
        store.RecordSeen(ChanA, []);
        Assert.True(store.HasSeen(ChanA));
    }

    [Fact]
    public void ACorruptStoreFileStartsEmpty()
    {
        var path = TempFile();
        File.WriteAllText(path, "{ this is not json");

        Assert.Empty(new SubscriptionStore(path).Channels);
    }

    // ---------------------------------------------------------------- poller

    private static FeedPoller PollerFor(SubscriptionStore store, Dictionary<string, List<FeedEntry>> feeds, params string[] failing) =>
        new(store, (id, _) =>
        {
            if (failing.Contains(id)) throw new HttpRequestException("boom");
            return Task.FromResult<IReadOnlyList<FeedEntry>>(feeds.TryGetValue(id, out var list) ? list.ToList() : new List<FeedEntry>());
        });

    [Fact]
    public async Task FirstPollRecordsVideosWithoutNotifying()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "Alpha");
        var feeds = new Dictionary<string, List<FeedEntry>> { [ChanA] = [Entry("aaaaaaaaaa1", ChanA), Entry("aaaaaaaaaa2", ChanA, 5)] };

        var result = await PollerFor(store, feeds).PollAsync();

        Assert.Equal(2, result.Entries.Count);
        Assert.Empty(result.NewEntries);
        Assert.True(store.HasSeen(ChanA));
    }

    [Fact]
    public async Task LaterPollsReportOnlyGenuinelyNewVideos()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "Alpha");
        var feeds = new Dictionary<string, List<FeedEntry>> { [ChanA] = [Entry("aaaaaaaaaa1", ChanA, 10)] };
        var poller = PollerFor(store, feeds);

        await poller.PollAsync();

        feeds[ChanA].Insert(0, Entry("aaaaaaaaaa2", ChanA, 1));
        var second = await poller.PollAsync();
        var third = await poller.PollAsync();

        Assert.Equal(new[] { "aaaaaaaaaa2" }, second.NewEntries.Select(e => e.VideoId));
        Assert.Equal(new[] { "aaaaaaaaaa2", "aaaaaaaaaa1" }, second.Entries.Select(e => e.VideoId));
        Assert.Empty(third.NewEntries);
    }

    [Fact]
    public async Task ChannelsWithNotificationsOffNeverReportNewVideos()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "Alpha");
        store.SetNotify(ChanA, false);
        var feeds = new Dictionary<string, List<FeedEntry>> { [ChanA] = [] };
        var poller = PollerFor(store, feeds);

        await poller.PollAsync();
        feeds[ChanA].Add(Entry("aaaaaaaaaa1", ChanA));
        var result = await poller.PollAsync();

        Assert.Empty(result.NewEntries);
        Assert.Single(result.Entries); // still shows up in the feed list
    }

    [Fact]
    public async Task AnEmptyChannelNotifiesWhenItFinallyUploads()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "Alpha");
        var feeds = new Dictionary<string, List<FeedEntry>> { [ChanA] = [] };
        var poller = PollerFor(store, feeds);

        await poller.PollAsync();
        feeds[ChanA].Add(Entry("aaaaaaaaaa1", ChanA));
        var result = await poller.PollAsync();

        Assert.Single(result.NewEntries);
    }

    [Fact]
    public async Task FailedChannelsAreCountedAndTheRestStillWork()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "Alpha");
        store.Add(ChanB, "Beta");
        var feeds = new Dictionary<string, List<FeedEntry>> { [ChanA] = [Entry("aaaaaaaaaa1", ChanA)] };

        var result = await PollerFor(store, feeds, failing: ChanB).PollAsync();

        Assert.Equal(1, result.FailedChannels);
        Assert.Single(result.Entries);
        Assert.False(store.HasSeen(ChanB)); // a failed fetch must not mark the channel as polled
    }

    [Fact]
    public async Task EntriesFromAllChannelsAreMergedNewestFirst()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "Alpha");
        store.Add(ChanB, "Beta");
        var feeds = new Dictionary<string, List<FeedEntry>>
        {
            [ChanA] = [Entry("aaaaaaaaaa1", ChanA, 30), Entry("aaaaaaaaaa2", ChanA, 10)],
            [ChanB] = [Entry("bbbbbbbbbb1", ChanB, 20)]
        };

        var result = await PollerFor(store, feeds).PollAsync();

        Assert.Equal(new[] { "aaaaaaaaaa2", "bbbbbbbbbb1", "aaaaaaaaaa1" }, result.Entries.Select(e => e.VideoId));
    }

    // ---------------------------------------------------------------- notifications

    [Fact]
    public void NotifySendEscapesMarkupAndEndsOptionParsing()
    {
        var args = NotifySend.BuildArguments("-evil title\nsecond line", "<b>Tom & Jerry</b>", withWatchAction: false);

        Assert.Equal("--", args[^3]);
        Assert.Equal("-evil title second line", args[^2]);
        Assert.Equal("&lt;b&gt;Tom &amp; Jerry&lt;/b&gt;", args[^1]);
        Assert.DoesNotContain("--wait", args);
    }

    [Fact]
    public void NotifySendActionVariantWaitsForAClick()
    {
        var args = NotifySend.BuildArguments("Title", "Body", withWatchAction: true);

        Assert.Contains("--wait", args);
        Assert.Contains("--action=watch=Watch", args);
    }

    [Fact]
    public void ParsesChannelVideosFromYtDlp()
    {
        var json = """
            { "channel": "Chan", "entries": [
              { "id": "aaaaaaaaaa1", "title": "One" },
              { "id": "UCshort", "title": "Skipped" },
              { "id": "aaaaaaaaaa2", "title": "Two", "channel": "Other" } ] }
            """;
        var list = YtDlpService.ParseChannelVideos(json, ChanA);

        Assert.Equal(2, list.Count);
        Assert.Equal("One", list[0].Title);
        Assert.Equal("Chan", list[0].ChannelName);
        Assert.Equal("Other", list[1].ChannelName);
        Assert.Equal(ChanA, list[0].ChannelId);
        Assert.Null(list[0].Published);
    }

    [Fact]
    public async Task PollReportsWhyAChannelFailed()
    {
        var store = new SubscriptionStore(TempFile());
        store.Add(ChanA, "A");
        var poller = new FeedPoller(store, (_, _) => throw new HttpRequestException("YouTube's feed answered 404 Not Found."));

        var result = await poller.PollAsync();

        Assert.Equal(1, result.FailedChannels);
        Assert.Contains("404", result.FirstError);
    }
}
