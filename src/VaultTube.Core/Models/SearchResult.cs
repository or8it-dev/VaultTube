namespace VaultTube.Core.Models;

/// <summary>One video from a yt-dlp search or a channel feed (no stream URLs yet).</summary>
public sealed record SearchResult
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Channel { get; init; }

    /// <summary>The channel's UC... ID when yt-dlp reported a valid one (needed to open the channel page).</summary>
    public string? ChannelId { get; init; }
    public double? DurationSeconds { get; init; }
    public long? ViewCount { get; init; }

    /// <summary>Upload time; only known for channel-feed items.</summary>
    public DateTimeOffset? PublishedUtc { get; init; }

    // Id is validated as an 11-character YouTube ID before a SearchResult is created.
    public string Url => "https://www.youtube.com/watch?v=" + Id;
    public string ThumbnailUrl => $"https://i.ytimg.com/vi/{Id}/mqdefault.jpg";
}
