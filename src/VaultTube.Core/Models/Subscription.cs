namespace VaultTube.Core.Models;

/// <summary>A channel the user follows locally (no Google sign-in needed).</summary>
public sealed class Subscription
{
    public string ChannelId { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Show a desktop notification for new uploads from this channel.</summary>
    public bool Notify { get; set; } = true;
}

/// <summary>One video from a channel's public Atom feed.</summary>
public sealed record FeedEntry
{
    public required string VideoId { get; init; }
    public required string Title { get; init; }
    public string? ChannelId { get; init; }
    public string? ChannelName { get; init; }
    public DateTimeOffset? Published { get; init; }

    public SearchResult ToSearchResult() => new()
    {
        Id = VideoId,
        Title = Title,
        Channel = ChannelName,
        ChannelId = ChannelId,
        PublishedUtc = Published
    };
}
