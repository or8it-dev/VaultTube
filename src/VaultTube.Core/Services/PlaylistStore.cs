using System.Text.Json;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

public enum AddToPlaylistResult
{
    Added,
    AlreadyThere,
    NoSuchPlaylist,
    Invalid,
    Full
}

/// <summary>
/// Local playlists, including a built-in "Watch later". Saved as playlists.json next to settings.json.
/// </summary>
public sealed class PlaylistStore
{
    public const string WatchLaterId = "watch-later";
    public const int MaxPlaylists = 50;
    public const int MaxVideosPerPlaylist = 500;
    public const int MaxNameLength = 80;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _path;
    private List<Playlist> _lists = new();

    public PlaylistStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.ConfigDir, "playlists.json");
        Load();
        EnsureWatchLater();
    }

    public string FilePath => _path;

    /// <summary>Watch later first, then the rest by name. Copies, safe to enumerate.</summary>
    public IReadOnlyList<Playlist> Playlists
    {
        get
        {
            lock (_gate)
            {
                return _lists
                    .OrderBy(l => l.IsWatchLater ? 0 : 1)
                    .ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(Copy)
                    .ToList();
            }
        }
    }

    public Playlist? Get(string id)
    {
        lock (_gate)
            return _lists.FirstOrDefault(l => l.Id == id) is { } list ? Copy(list) : null;
    }

    public bool Contains(string playlistId, string videoId)
    {
        lock (_gate)
            return _lists.FirstOrDefault(l => l.Id == playlistId)?.Videos.Any(v => v.VideoId == videoId) ?? false;
    }

    /// <summary>Creates a playlist. Returns null when the name is empty, too long or already used, or there are too many.</summary>
    public Playlist? Create(string name)
    {
        var clean = CleanName(name);
        if (clean is null) return null;

        lock (_gate)
        {
            if (_lists.Count >= MaxPlaylists) return null;
            if (_lists.Any(l => string.Equals(l.Name, clean, StringComparison.CurrentCultureIgnoreCase))) return null;

            var list = new Playlist { Id = Guid.NewGuid().ToString("N"), Name = clean };
            _lists.Add(list);
            return Copy(list);
        }
    }

    /// <summary>Renames a playlist. Watch later can't be renamed.</summary>
    public bool Rename(string id, string name)
    {
        var clean = CleanName(name);
        if (clean is null || id == WatchLaterId) return false;

        lock (_gate)
        {
            var list = _lists.FirstOrDefault(l => l.Id == id);
            if (list is null) return false;

            if (_lists.Any(l => l.Id != id && string.Equals(l.Name, clean, StringComparison.CurrentCultureIgnoreCase)))
                return false;

            list.Name = clean;
            return true;
        }
    }

    /// <summary>Deletes a playlist. Watch later can't be deleted.</summary>
    public bool Delete(string id)
    {
        if (id == WatchLaterId) return false;

        lock (_gate)
            return _lists.RemoveAll(l => l.Id == id) > 0;
    }

    public AddToPlaylistResult AddVideo(string playlistId, string videoId, string title, string? channel, double? durationSeconds, DateTimeOffset now)
    {
        if (!YouTubeIds.IsVideoId(videoId)) return AddToPlaylistResult.Invalid;

        lock (_gate)
        {
            var list = _lists.FirstOrDefault(l => l.Id == playlistId);
            if (list is null) return AddToPlaylistResult.NoSuchPlaylist;
            if (list.Videos.Any(v => v.VideoId == videoId)) return AddToPlaylistResult.AlreadyThere;
            if (list.Videos.Count >= MaxVideosPerPlaylist) return AddToPlaylistResult.Full;

            list.Videos.Add(new PlaylistVideo
            {
                VideoId = videoId,
                Title = string.IsNullOrWhiteSpace(title) ? "(untitled)" : title,
                Channel = channel,
                DurationSeconds = durationSeconds,
                AddedUtc = now
            });
            return AddToPlaylistResult.Added;
        }
    }

    public bool RemoveVideo(string playlistId, string videoId)
    {
        lock (_gate)
            return _lists.FirstOrDefault(l => l.Id == playlistId)?.Videos.RemoveAll(v => v.VideoId == videoId) > 0;
    }

    /// <summary>Moves a video up (negative) or down (positive) by that many places, stopping at the ends.</summary>
    public bool Move(string playlistId, string videoId, int delta)
    {
        lock (_gate)
        {
            var videos = _lists.FirstOrDefault(l => l.Id == playlistId)?.Videos;
            var index = videos?.FindIndex(v => v.VideoId == videoId) ?? -1;
            if (videos is null || index < 0) return false;

            var target = Math.Clamp(index + delta, 0, videos.Count - 1);
            if (target == index) return false;

            var video = videos[index];
            videos.RemoveAt(index);
            videos.Insert(target, video);
            return true;
        }
    }

    /// <summary>Writes the file atomically. Never throws; playlists are best-effort.</summary>
    public void Save()
    {
        try
        {
            string json;
            lock (_gate)
                json = JsonSerializer.Serialize(_lists, JsonOptions);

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

    private static string? CleanName(string? name)
    {
        var clean = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length is > 0 and <= MaxNameLength ? clean : null;
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var loaded = JsonSerializer.Deserialize<List<Playlist>>(File.ReadAllText(_path));
            if (loaded is null) return;

            _lists = loaded
                .Where(l => !string.IsNullOrWhiteSpace(l.Id) && !string.IsNullOrWhiteSpace(l.Name))
                .Take(MaxPlaylists)
                .ToList();

            foreach (var list in _lists)
            {
                list.Videos = list.Videos.Where(v => YouTubeIds.IsVideoId(v.VideoId))
                    .GroupBy(v => v.VideoId).Select(g => g.First())
                    .Take(MaxVideosPerPlaylist).ToList();
            }
        }
        catch (Exception)
        {
            _lists = new();
        }
    }

    private void EnsureWatchLater()
    {
        lock (_gate)
        {
            if (_lists.Any(l => l.Id == WatchLaterId)) return;
            _lists.Add(new Playlist { Id = WatchLaterId, Name = "Watch later" });
        }
    }

    private static Playlist Copy(Playlist p) => new()
    {
        Id = p.Id,
        Name = p.Name,
        Videos = p.Videos.Select(v => new PlaylistVideo
        {
            VideoId = v.VideoId,
            Title = v.Title,
            Channel = v.Channel,
            DurationSeconds = v.DurationSeconds,
            AddedUtc = v.AddedUtc
        }).ToList()
    };
}
