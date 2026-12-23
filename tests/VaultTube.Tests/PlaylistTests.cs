using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class PlaylistTests
{
    private const string VidA = "aaaaaaaaaa1";
    private const string VidB = "bbbbbbbbbb2";
    private const string VidC = "cccccccccc3";
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static string TempFile() =>
        Path.Combine(Path.GetTempPath(), "vt-playlists-" + Guid.NewGuid().ToString("N") + ".json");

    private static AddToPlaylistResult Add(PlaylistStore store, string playlist, string video) =>
        store.AddVideo(playlist, video, "Title " + video, "Chan", 120, T0);

    private static string Ids(Playlist list) => string.Join(",", list.Videos.Select(v => v.VideoId));

    [Fact]
    public void WatchLaterAlwaysExistsAndComesFirst()
    {
        var store = new PlaylistStore(TempFile());
        store.Create("Aardvarks");

        var lists = store.Playlists;
        Assert.Equal(PlaylistStore.WatchLaterId, lists[0].Id);
        Assert.True(lists[0].IsWatchLater);
        Assert.Equal(2, lists.Count);
    }

    [Fact]
    public void CreatesWithATidiedName()
    {
        var store = new PlaylistStore(TempFile());
        var list = store.Create("   Road   trip  ");

        Assert.NotNull(list);
        Assert.Equal("Road trip", list!.Name);
        Assert.False(list.IsWatchLater);
    }

    [Theory]
    [InlineData("")]
    [InlineData("    ")]
    public void RejectsEmptyNames(string name) => Assert.Null(new PlaylistStore(TempFile()).Create(name));

    [Fact]
    public void RejectsTooLongAndDuplicateNames()
    {
        var store = new PlaylistStore(TempFile());
        Assert.Null(store.Create(new string('x', PlaylistStore.MaxNameLength + 1)));

        Assert.NotNull(store.Create("Music"));
        Assert.Null(store.Create("music"));
        Assert.Null(store.Create("Watch later"));
    }

    [Fact]
    public void LimitsTheNumberOfPlaylists()
    {
        var store = new PlaylistStore(TempFile());
        for (var i = 0; i < PlaylistStore.MaxPlaylists - 1; i++)
            Assert.NotNull(store.Create("List " + i));

        Assert.Null(store.Create("One too many"));
    }

    [Fact]
    public void RenameAndDeleteExceptWatchLater()
    {
        var store = new PlaylistStore(TempFile());
        var list = store.Create("Old")!;

        Assert.True(store.Rename(list.Id, "New"));
        Assert.Equal("New", store.Get(list.Id)!.Name);
        Assert.False(store.Rename(PlaylistStore.WatchLaterId, "Nope"));
        Assert.False(store.Delete(PlaylistStore.WatchLaterId));

        Assert.True(store.Delete(list.Id));
        Assert.Null(store.Get(list.Id));
        Assert.False(store.Delete(list.Id));
    }

    [Fact]
    public void RenameRefusesAnotherListsName()
    {
        var store = new PlaylistStore(TempFile());
        store.Create("One");
        var two = store.Create("Two")!;

        Assert.False(store.Rename(two.Id, "one"));
        Assert.True(store.Rename(two.Id, "TWO")); // changing only the case of its own name is fine
    }

    [Fact]
    public void AddsOnceAndReportsWhy()
    {
        var store = new PlaylistStore(TempFile());
        var id = PlaylistStore.WatchLaterId;

        Assert.Equal(AddToPlaylistResult.Added, Add(store, id, VidA));
        Assert.Equal(AddToPlaylistResult.AlreadyThere, Add(store, id, VidA));
        Assert.Equal(AddToPlaylistResult.NoSuchPlaylist, Add(store, "missing", VidA));
        Assert.Equal(AddToPlaylistResult.Invalid, store.AddVideo(id, "bad", "t", null, null, T0));

        Assert.True(store.Contains(id, VidA));
        Assert.False(store.Contains(id, VidB));
        Assert.Single(store.Get(id)!.Videos);
    }

    [Fact]
    public void PlaylistsHaveAVideoLimit()
    {
        var store = new PlaylistStore(TempFile());
        for (var i = 0; i < PlaylistStore.MaxVideosPerPlaylist; i++)
            Assert.Equal(AddToPlaylistResult.Added, Add(store, PlaylistStore.WatchLaterId, $"v{i:D10}"));

        Assert.Equal(AddToPlaylistResult.Full, Add(store, PlaylistStore.WatchLaterId, VidA));
    }

    [Fact]
    public void RemovesAndReorders()
    {
        var store = new PlaylistStore(TempFile());
        var id = PlaylistStore.WatchLaterId;
        Add(store, id, VidA);
        Add(store, id, VidB);
        Add(store, id, VidC);

        Assert.True(store.Move(id, VidC, -1));
        Assert.Equal($"{VidA},{VidC},{VidB}", Ids(store.Get(id)!));

        Assert.True(store.Move(id, VidA, 5)); // stops at the end
        Assert.Equal($"{VidC},{VidB},{VidA}", Ids(store.Get(id)!));

        Assert.False(store.Move(id, VidC, -1)); // already first
        Assert.False(store.Move(id, "missing0001", 1));

        Assert.True(store.RemoveVideo(id, VidB));
        Assert.False(store.RemoveVideo(id, VidB));
        Assert.Equal($"{VidC},{VidA}", Ids(store.Get(id)!));
    }

    [Fact]
    public void ReturnedPlaylistsAreCopies()
    {
        var store = new PlaylistStore(TempFile());
        Add(store, PlaylistStore.WatchLaterId, VidA);

        store.Get(PlaylistStore.WatchLaterId)!.Videos.Clear();
        Assert.Single(store.Get(PlaylistStore.WatchLaterId)!.Videos);
    }

    [Fact]
    public void SavesAndReloads()
    {
        var path = TempFile();
        var store = new PlaylistStore(path);
        var list = store.Create("Music")!;
        Add(store, list.Id, VidA);
        Add(store, PlaylistStore.WatchLaterId, VidB);
        store.Save();

        var reloaded = new PlaylistStore(path);
        Assert.Equal(2, reloaded.Playlists.Count);
        Assert.Equal(VidA, reloaded.Get(list.Id)!.Videos[0].VideoId);
        Assert.Equal("Chan", reloaded.Get(list.Id)!.Videos[0].Channel);
        Assert.True(reloaded.Contains(PlaylistStore.WatchLaterId, VidB));
    }

    [Fact]
    public void ACorruptFileStartsWithJustWatchLater()
    {
        var path = TempFile();
        File.WriteAllText(path, "[ nope");

        var store = new PlaylistStore(path);
        Assert.Single(store.Playlists);
        Assert.True(store.Playlists[0].IsWatchLater);
    }

    [Fact]
    public void LoadingDropsBadVideosAndDuplicates()
    {
        var path = TempFile();
        File.WriteAllText(path, """
            [ { "Id": "watch-later", "Name": "Watch later", "Videos": [
                { "VideoId": "aaaaaaaaaa1", "Title": "A" },
                { "VideoId": "aaaaaaaaaa1", "Title": "A again" },
                { "VideoId": "nope", "Title": "bad" } ] } ]
            """);

        var list = new PlaylistStore(path).Get(PlaylistStore.WatchLaterId)!;
        Assert.Single(list.Videos);
        Assert.Equal("A", list.Videos[0].Title);
    }

    [Fact]
    public void ConvertsToASearchResult()
    {
        var store = new PlaylistStore(TempFile());
        Add(store, PlaylistStore.WatchLaterId, VidA);

        var result = store.Get(PlaylistStore.WatchLaterId)!.Videos[0].ToSearchResult();
        Assert.Equal(VidA, result.Id);
        Assert.Equal("Title " + VidA, result.Title);
        Assert.Equal(120, result.DurationSeconds);
    }
}
