namespace VaultTube.Core.Models;

/// <summary>A video saved in a local playlist.</summary>
public sealed class PlaylistVideo
{
    public string VideoId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Channel { get; set; }
    public double? DurationSeconds { get; set; }
    public DateTimeOffset AddedUtc { get; set; }

    public SearchResult ToSearchResult() => new()
    {
        Id = VideoId,
        Title = Title,
        Channel = Channel,
        DurationSeconds = DurationSeconds
    };
}

/// <summary>A playlist kept on this computer (no Google account involved).</summary>
public sealed class Playlist
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<PlaylistVideo> Videos { get; set; } = new();

    public bool IsWatchLater => Id == Services.PlaylistStore.WatchLaterId;
}
