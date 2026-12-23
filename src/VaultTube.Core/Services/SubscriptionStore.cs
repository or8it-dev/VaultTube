using System.Text.Json;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>
/// Keeps the subscribed channels, plus which videos have already been seen per channel (so only genuinely
/// new uploads trigger notifications). Saved as subscriptions.json next to settings.json.
/// </summary>
public sealed class SubscriptionStore
{
    private const int MaxSeenPerChannel = 100;

    private sealed class Data
    {
        public List<Subscription> Channels { get; set; } = new();
        public Dictionary<string, List<string>> Seen { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _path;
    private Data _data = new();

    public SubscriptionStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.ConfigDir, "subscriptions.json");
        Load();
    }

    public string FilePath => _path;

    /// <summary>A snapshot copy, safe to enumerate while other threads change the store.</summary>
    public IReadOnlyList<Subscription> Channels
    {
        get
        {
            lock (_gate)
                return _data.Channels.Select(Copy).ToList();
        }
    }

    public bool IsSubscribed(string channelId)
    {
        lock (_gate)
            return _data.Channels.Any(c => c.ChannelId == channelId);
    }

    /// <summary>Adds a channel. Returns false if it was already subscribed (its name is refreshed) or the ID is invalid.</summary>
    public bool Add(string channelId, string name)
    {
        var added = AddCore(channelId, name);
        Save();
        return added;
    }

    /// <summary>Adds many channels with a single save. Returns how many were new.</summary>
    public int AddRange(IEnumerable<(string ChannelId, string Name)> channels)
    {
        var count = channels.Count(c => AddCore(c.ChannelId, c.Name));
        Save();
        return count;
    }

    public bool Remove(string channelId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _data.Channels.RemoveAll(c => c.ChannelId == channelId) > 0;
            _data.Seen.Remove(channelId);
        }

        if (removed) Save();
        return removed;
    }

    public void SetNotify(string channelId, bool notify)
    {
        lock (_gate)
        {
            var channel = _data.Channels.FirstOrDefault(c => c.ChannelId == channelId);
            if (channel is null) return;
            channel.Notify = notify;
        }

        Save();
    }

    /// <summary>True once a channel has been polled at least once (even if it had no videos yet).</summary>
    public bool HasSeen(string channelId)
    {
        lock (_gate)
            return _data.Seen.ContainsKey(channelId);
    }

    public HashSet<string> GetSeen(string channelId)
    {
        lock (_gate)
            return _data.Seen.TryGetValue(channelId, out var ids) ? new HashSet<string>(ids) : new HashSet<string>();
    }

    /// <summary>Remembers video IDs for a channel (newest first, capped). Always marks the channel as polled.</summary>
    public void RecordSeen(string channelId, IEnumerable<string> videoIds)
    {
        lock (_gate)
        {
            var existing = _data.Seen.TryGetValue(channelId, out var current) ? current : new List<string>();
            _data.Seen[channelId] = videoIds
                .Concat(existing)
                .Distinct()
                .Take(MaxSeenPerChannel)
                .ToList();
        }
    }

    public void Save()
    {
        try
        {
            string json;
            lock (_gate)
                json = JsonSerializer.Serialize(_data, JsonOptions);

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            // Write to a temp file first so a crash mid-write can't corrupt the real one.
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception)
        {
            // Best effort: losing a subscription change is better than crashing.
        }
    }

    private bool AddCore(string channelId, string name)
    {
        if (!YouTubeIds.IsChannelId(channelId)) return false;

        var cleanName = string.IsNullOrWhiteSpace(name) ? channelId : name.Trim();

        lock (_gate)
        {
            var existing = _data.Channels.FirstOrDefault(c => c.ChannelId == channelId);
            if (existing is not null)
            {
                if (existing.Name == existing.ChannelId) existing.Name = cleanName;
                return false;
            }

            _data.Channels.Add(new Subscription { ChannelId = channelId, Name = cleanName });
            return true;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(_path), JsonOptions) ?? new Data();
        }
        catch (Exception)
        {
            // A corrupt file should never stop the app from starting.
            _data = new Data();
        }
    }

    private static Subscription Copy(Subscription s) =>
        new() { ChannelId = s.ChannelId, Name = s.Name, Notify = s.Notify };
}
