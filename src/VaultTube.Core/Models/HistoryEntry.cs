namespace VaultTube.Core.Models;

/// <summary>A video the user has played, with where they stopped.</summary>
public sealed class HistoryEntry
{
    public string VideoId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Channel { get; set; }
    public double? DurationSeconds { get; set; }

    /// <summary>Last known playback position.</summary>
    public double PositionSeconds { get; set; }

    public DateTimeOffset LastWatchedUtc { get; set; }

    public SearchResult ToSearchResult() => new()
    {
        Id = VideoId,
        Title = Title,
        Channel = Channel,
        DurationSeconds = DurationSeconds,
        PublishedUtc = null
    };
}
