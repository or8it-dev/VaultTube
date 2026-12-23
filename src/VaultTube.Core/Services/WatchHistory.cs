using System.Text.Json;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>
/// Remembers what was played and where it stopped, so a video can resume. Saved as history.json next to
/// settings.json. Everything stays on this computer.
/// </summary>
public sealed class WatchHistory
{
    private const int MaxEntries = 300;

    /// <summary>Positions shorter than this aren't worth resuming.</summary>
    public const double MinResumeSeconds = 15;

    /// <summary>A video that is this close to its end counts as finished.</summary>
    public const double FinishedMarginSeconds = 30;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _path;
    private List<HistoryEntry> _entries = new();

    public WatchHistory(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.ConfigDir, "history.json");
        Load();
    }

    public string FilePath => _path;

    /// <summary>Newest first. A copy, safe to enumerate while playback updates positions.</summary>
    public IReadOnlyList<HistoryEntry> Entries
    {
        get
        {
            lock (_gate)
                return _entries.OrderByDescending(e => e.LastWatchedUtc).Select(Copy).ToList();
        }
    }

    /// <summary>Notes that a video was opened for playback. Keeps its saved position.</summary>
    public void Record(string videoId, string title, string? channel, double? durationSeconds, DateTimeOffset now)
    {
        if (!YouTubeIds.IsVideoId(videoId)) return;

        lock (_gate)
        {
            var entry = _entries.FirstOrDefault(e => e.VideoId == videoId);
            if (entry is null)
            {
                entry = new HistoryEntry { VideoId = videoId };
                _entries.Add(entry);
            }

            entry.Title = string.IsNullOrWhiteSpace(title) ? "(untitled)" : title;
            entry.Channel = channel;
            entry.DurationSeconds = durationSeconds ?? entry.DurationSeconds;
            entry.LastWatchedUtc = now;

            if (_entries.Count > MaxEntries)
            {
                _entries = _entries.OrderByDescending(e => e.LastWatchedUtc).Take(MaxEntries).ToList();
            }
        }
    }

    /// <summary>Updates where playback is. A video within the last seconds is stored as finished (position 0).</summary>
    public void UpdatePosition(string videoId, double positionSeconds, double? durationSeconds)
    {
        lock (_gate)
        {
            var entry = _entries.FirstOrDefault(e => e.VideoId == videoId);
            if (entry is null) return;

            var duration = durationSeconds ?? entry.DurationSeconds;
            if (durationSeconds is > 0) entry.DurationSeconds = durationSeconds;

            entry.PositionSeconds = duration is > 0 && positionSeconds >= duration.Value - FinishedMarginSeconds
                ? 0
                : Math.Max(0, positionSeconds);
        }
    }

    /// <summary>Where to resume, or null to start from the beginning.</summary>
    public double? GetResumePosition(string videoId)
    {
        lock (_gate)
        {
            var entry = _entries.FirstOrDefault(e => e.VideoId == videoId);
            if (entry is null || entry.PositionSeconds < MinResumeSeconds) return null;

            if (entry.DurationSeconds is > 0 &&
                entry.PositionSeconds >= entry.DurationSeconds.Value - FinishedMarginSeconds)
                return null;

            return entry.PositionSeconds;
        }
    }

    public bool Remove(string videoId)
    {
        lock (_gate)
            return _entries.RemoveAll(e => e.VideoId == videoId) > 0;
    }

    public void Clear()
    {
        lock (_gate)
            _entries.Clear();
    }

    /// <summary>Writes the file atomically (temp file then replace). Never throws; history is best-effort.</summary>
    public void Save()
    {
        try
        {
            string json;
            lock (_gate)
                json = JsonSerializer.Serialize(_entries, JsonOptions);

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var loaded = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(_path));
            if (loaded is null) return;

            _entries = loaded.Where(e => YouTubeIds.IsVideoId(e.VideoId)).Take(MaxEntries).ToList();
        }
        catch (Exception)
        {
            _entries = new();
        }
    }

    private static HistoryEntry Copy(HistoryEntry e) => new()
    {
        VideoId = e.VideoId,
        Title = e.Title,
        Channel = e.Channel,
        DurationSeconds = e.DurationSeconds,
        PositionSeconds = e.PositionSeconds,
        LastWatchedUtc = e.LastWatchedUtc
    };
}
