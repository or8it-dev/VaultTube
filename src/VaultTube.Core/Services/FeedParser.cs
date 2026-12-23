using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>Reads a channel's public Atom feed (youtube.com/feeds/videos.xml?channel_id=...).</summary>
public static class FeedParser
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace Yt = "http://www.youtube.com/xml/schemas/2015";

    public static IReadOnlyList<FeedEntry> Parse(string xml)
    {
        // DTD processing is prohibited and no resolver is set, so a hostile feed can't pull in external data.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 5_000_000
        };

        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var doc = XDocument.Load(reader);

        var feedAuthor = doc.Root?.Element(Atom + "author")?.Element(Atom + "name")?.Value;
        var feedChannelId = doc.Root?.Element(Yt + "channelId")?.Value;

        var entries = new List<FeedEntry>();
        foreach (var entry in doc.Descendants(Atom + "entry"))
        {
            var videoId = entry.Element(Yt + "videoId")?.Value?.Trim();
            if (!YouTubeIds.IsVideoId(videoId)) continue;

            DateTimeOffset? published = null;
            var publishedText = entry.Element(Atom + "published")?.Value;
            if (DateTimeOffset.TryParse(publishedText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
                published = parsed.ToUniversalTime();

            entries.Add(new FeedEntry
            {
                VideoId = videoId!,
                Title = entry.Element(Atom + "title")?.Value?.Trim() is { Length: > 0 } title ? title : "(untitled)",
                ChannelId = entry.Element(Yt + "channelId")?.Value ?? feedChannelId,
                ChannelName = entry.Element(Atom + "author")?.Element(Atom + "name")?.Value ?? feedAuthor,
                Published = published
            });
        }

        return entries;
    }
}
