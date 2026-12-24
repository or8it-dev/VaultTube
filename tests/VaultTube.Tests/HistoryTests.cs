using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class HistoryTests
{
    private const string VidA = "aaaaaaaaaa1";
    private const string VidB = "bbbbbbbbbb2";
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static string TempFile() =>
        Path.Combine(Path.GetTempPath(), "vt-history-" + Guid.NewGuid().ToString("N") + ".json");

    [Theory]
    [InlineData("VTPOS 28.5 14390.1", 28.5, 14390.1)]
    [InlineData("VTPOS 0 100", 0d, 100d)]
    [InlineData("  VTPOS 12 60  ", 12d, 60d)]
    public void ParsesStatusLines(string line, double position, double duration)
    {
        Assert.True(MpvProgress.TryParse(line, out var progress));
        Assert.Equal(position, progress.PositionSeconds);
        Assert.Equal(duration, progress.DurationSeconds);
    }

    [Theory]
    [InlineData("VTPOS (unavailable) (unavailable)")]
    [InlineData("VTPOS -5 10")]
    [InlineData("VTPOS NaN 10")]
    [InlineData("AV: 00:00:28 / 03:59:50")]
    [InlineData("")]
    public void IgnoresOtherLines(string line) => Assert.False(MpvProgress.TryParse(line, out _));

    [Fact]
    public void IgnoresANullLine() => Assert.False(MpvProgress.TryParse(null, out _));

    [Fact]
    public void AnUnknownDurationIsKeptAsNull()
    {
        Assert.True(MpvProgress.TryParse("VTPOS 30 (unavailable)", out var progress));
        Assert.Null(progress.DurationSeconds);
    }

    [Fact]
    public void RecordsVideosNewestFirst()
    {
        var history = new WatchHistory(TempFile());
        history.Record(VidA, "A", "Chan", 600, T0);
        history.Record(VidB, "B", null, null, T0.AddMinutes(5));

        Assert.Equal(VidB + "," + VidA, string.Join(",", history.Entries.Select(e => e.VideoId)));

        history.Record(VidA, "A again", "Chan", 600, T0.AddMinutes(10));
        Assert.Equal(VidA, history.Entries[0].VideoId);
        Assert.Equal(2, history.Entries.Count);
    }

    [Fact]
    public void IgnoresInvalidVideoIds()
    {
        var history = new WatchHistory(TempFile());
        history.Record("short", "x", null, null, T0);
        Assert.Empty(history.Entries);
    }

    [Fact]
    public void ResumesFromTheSavedPosition()
    {
        var history = new WatchHistory(TempFile());
        history.Record(VidA, "A", null, 600, T0);
        history.UpdatePosition(VidA, 245, 600);

        Assert.Equal(245, history.GetResumePosition(VidA));

        // Playing it again keeps the position.
        history.Record(VidA, "A", null, 600, T0.AddHours(1));
        Assert.Equal(245, history.GetResumePosition(VidA));
    }

    [Fact]
    public void ShortAndFinishedVideosDoNotResume()
    {
        var history = new WatchHistory(TempFile());
        history.Record(VidA, "A", null, 600, T0);

        history.UpdatePosition(VidA, 5, 600);
        Assert.Null(history.GetResumePosition(VidA));

        history.UpdatePosition(VidA, 590, 600); // within 30s of the end: counts as finished
        Assert.Null(history.GetResumePosition(VidA));
        Assert.Equal(0, history.Entries[0].PositionSeconds);

        Assert.Null(history.GetResumePosition(VidB)); // never played
    }

    [Fact]
    public void RemoveAndClear()
    {
        var history = new WatchHistory(TempFile());
        history.Record(VidA, "A", null, null, T0);
        history.Record(VidB, "B", null, null, T0);

        Assert.True(history.Remove(VidA));
        Assert.False(history.Remove(VidA));
        Assert.Single(history.Entries);

        history.Clear();
        Assert.Empty(history.Entries);
    }

    [Fact]
    public void SavesAndReloads()
    {
        var path = TempFile();
        var history = new WatchHistory(path);
        history.Record(VidA, "A", "Chan", 600, T0);
        history.UpdatePosition(VidA, 100, 600);
        history.Save();

        var reloaded = new WatchHistory(path);
        Assert.Equal(100, reloaded.GetResumePosition(VidA));
        Assert.Equal("Chan", reloaded.Entries[0].Channel);
    }

    [Fact]
    public void ACorruptFileStartsEmpty()
    {
        var path = TempFile();
        File.WriteAllText(path, "{ not json");
        Assert.Empty(new WatchHistory(path).Entries);
    }

    [Fact]
    public void KeepsOnlyTheNewestEntries()
    {
        var history = new WatchHistory(TempFile());
        for (var i = 0; i < 320; i++)
            history.Record($"v{i:D10}", "t" + i, null, null, T0.AddMinutes(i));

        Assert.Equal(300, history.Entries.Count);
        Assert.Equal("v0000000319", history.Entries[0].VideoId);
    }

    // ---------------------------------------------------------------- mpv arguments and progress

    [Fact]
    public void StartPositionIsPassedToMpv()
    {
        var request = new PlaybackRequest("https://v", null, "T", null, null, 245.5);
        var args = MpvPlayerService.BuildArguments(request, SmoothnessMode.Off);

        Assert.Contains("--start=245.5", args);
        Assert.Equal("--", args[^2]);
    }

    [Fact]
    public void NoStartArgumentForTheBeginning()
    {
        var args = MpvPlayerService.BuildArguments(new PlaybackRequest("https://v", null, "T", null), SmoothnessMode.Off);
        Assert.False(args.Any(a => a.StartsWith("--start")));

        var fallback = MpvPlayerService.BuildFallbackArguments(
            new YtdlFallbackRequest("https://p", "best", "T", null, 90), SmoothnessMode.Off);
        Assert.Contains("--start=90", fallback);
    }

    [Fact]
    public async Task ReadsPositionsFromMpvOutput()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = Path.Combine(Path.GetTempPath(), "vt-mpv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var script = Path.Combine(dir, "fake-mpv");
            File.WriteAllText(script,
                "#!/bin/sh\n" +
                "printf 'VTPOS 20 100\\r'\n" +
                "printf 'VTPOS 21 100\\r'\n" +      // throttled away
                "echo 'some other message' 1>&2\n" +
                "sleep 3.5\n" +   // well past the 2 s throttle, even on a slow CI machine
                
                "printf 'VTPOS 44.5 100\\r'\n" +
                "exit 0\n");
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var seen = new List<MpvProgress>();
            var player = new MpvPlayerService(script);
            var result = await player.PlayAsync(
                new PlaybackRequest("https://v", null, "T", null), SmoothnessMode.Off,
                onProgress: p => { lock (seen) seen.Add(p); });

            Assert.Equal(PlaybackOutcome.Finished, result.Outcome);
            Assert.Equal(2, seen.Count);
            Assert.Equal(20, seen[0].PositionSeconds);
            Assert.Equal(44.5, seen[1].PositionSeconds);
            Assert.Equal(100, seen[1].DurationSeconds);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
