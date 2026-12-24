namespace VaultTube.Core.Models;

public sealed record VideoInfo
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string WebpageUrl { get; init; }
    public string? Channel { get; init; }
    public string? ChannelId { get; init; }
    public string? Description { get; init; }
    public double? DurationSeconds { get; init; }
    public string? ThumbnailUrl { get; init; }

    /// <summary>User-Agent yt-dlp used to resolve the streams; mpv should reuse it.</summary>
    public string? UserAgent { get; init; }

    public IReadOnlyList<VideoChapter> Chapters { get; init; } = [];

    public IReadOnlyList<StreamFormat> Formats { get; init; } = [];
}
