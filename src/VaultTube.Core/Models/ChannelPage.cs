namespace VaultTube.Core.Models;

/// <summary>What the channel page shows: who the channel is and its newest uploads.</summary>
public sealed record ChannelPage(
    string Id,
    string Name,
    string? Description,
    long? FollowerCount,
    IReadOnlyList<SearchResult> Videos);
