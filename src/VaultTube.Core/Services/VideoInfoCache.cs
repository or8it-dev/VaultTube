using System.Diagnostics.CodeAnalysis;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>
/// Remembers resolved videos for a few hours. YouTube stream URLs expire (after roughly six hours),
/// so entries are dropped well before that and re-resolved on demand.
/// </summary>
public sealed class VideoInfoCache
{
    private const int MaxEntries = 100;

    private sealed record Entry(VideoInfo Info, DateTimeOffset StoredAt);

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _items = new();
    private readonly TimeSpan _ttl;
    private readonly Func<DateTimeOffset> _clock;

    public VideoInfoCache(TimeSpan? ttl = null, Func<DateTimeOffset>? clock = null)
    {
        _ttl = ttl ?? TimeSpan.FromHours(3);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public bool TryGet(string key, [NotNullWhen(true)] out VideoInfo? info)
    {
        lock (_gate)
        {
            if (_items.TryGetValue(key, out var entry))
            {
                if (_clock() - entry.StoredAt < _ttl)
                {
                    info = entry.Info;
                    return true;
                }

                _items.Remove(key);
            }
        }

        info = null;
        return false;
    }

    public void Set(string key, VideoInfo info)
    {
        lock (_gate)
        {
            if (!_items.ContainsKey(key) && _items.Count >= MaxEntries)
            {
                var oldest = _items.MinBy(kv => kv.Value.StoredAt).Key;
                _items.Remove(oldest);
            }

            _items[key] = new Entry(info, _clock());
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
        }
    }
}
