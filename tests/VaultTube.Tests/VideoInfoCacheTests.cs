using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class VideoInfoCacheTests
{
    private static VideoInfo Info(string id) =>
        new() { Id = id, Title = "Title " + id, WebpageUrl = "https://example.test/" + id };

    [Fact]
    public void ReturnsEntriesUntilTheyExpire()
    {
        var now = DateTimeOffset.UnixEpoch;
        var cache = new VideoInfoCache(TimeSpan.FromHours(3), () => now);

        cache.Set("a", Info("a"));

        now = DateTimeOffset.UnixEpoch.AddHours(2).AddMinutes(59);
        Assert.True(cache.TryGet("a", out var hit));
        Assert.Equal("a", hit!.Id);

        now = DateTimeOffset.UnixEpoch.AddHours(3).AddMinutes(1);
        Assert.False(cache.TryGet("a", out _));
    }

    [Fact]
    public void CanBeRefilledAfterExpiry()
    {
        var now = DateTimeOffset.UnixEpoch;
        var cache = new VideoInfoCache(TimeSpan.FromHours(1), () => now);

        cache.Set("a", Info("old"));
        now = now.AddHours(2);
        Assert.False(cache.TryGet("a", out _));

        cache.Set("a", Info("new"));
        Assert.True(cache.TryGet("a", out var info));
        Assert.Equal("new", info!.Id);
    }

    [Fact]
    public void ClearRemovesEverything()
    {
        var cache = new VideoInfoCache();
        cache.Set("a", Info("a"));

        cache.Clear();

        Assert.False(cache.TryGet("a", out _));
    }

    [Fact]
    public void EvictsTheOldestEntryWhenFull()
    {
        var now = DateTimeOffset.UnixEpoch;
        var cache = new VideoInfoCache(TimeSpan.FromDays(1), () => now);

        for (var i = 0; i <= 100; i++)
        {
            now = now.AddSeconds(1);
            cache.Set($"k{i}", Info($"k{i}"));
        }

        Assert.False(cache.TryGet("k0", out _));
        Assert.True(cache.TryGet("k1", out _));
        Assert.True(cache.TryGet("k100", out _));
    }
}
