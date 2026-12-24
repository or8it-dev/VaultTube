using VaultTube.Core.Mpv;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

/// <summary>Drives the real libmpv without a window. These return early on a computer without libmpv.</summary>
public class MpvEngineTests
{
    private static bool LibMpvMissing => !OperatingSystem.IsLinux() || !File.Exists("/lib/x86_64-linux-gnu/libmpv.so.2") &&
                                         !File.Exists("/usr/lib64/libmpv.so.2") && !File.Exists("/usr/lib/libmpv.so.2");

    private static MpvLoad Test(string source, double? start = null) => new(source, [], start);

    [Fact]
    public async Task PlaysAShortClipToTheEndAndReportsPositions()
    {
        if (LibMpvMissing) return;

        using var engine = new MpvEngine("no", 80, headless: true);
        var states = new List<MpvState>();
        engine.StateChanged += s => { lock (states) states.Add(s); };

        var result = await engine.LoadAsync(Test("av://lavfi:testsrc=duration=1.5:size=64x64:rate=25")).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(PlaybackOutcome.Finished, result.Outcome);
        lock (states)
        {
            Assert.True(states.Count > 2);
            Assert.True(states.Any(s => s.Loaded));
            Assert.True(states.Max(s => s.PositionSeconds) > 0.5);
            Assert.True(states.Any(s => s.DurationSeconds is > 1));
        }
    }

    [Fact]
    public async Task ReportsALoadFailureForAMissingFile()
    {
        if (LibMpvMissing) return;

        using var engine = new MpvEngine("no", 100, headless: true);
        var result = await engine.LoadAsync(Test("/definitely/not/here.mkv")).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(PlaybackOutcome.LoadFailed, result.Outcome);
    }

    [Fact]
    public async Task StopEndsPlaybackAsStopped()
    {
        if (LibMpvMissing) return;

        using var engine = new MpvEngine("no", 100, headless: true);
        var task = engine.LoadAsync(Test("av://lavfi:testsrc=duration=60:size=64x64:rate=25"));

        await Task.Delay(800);
        engine.Stop();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(PlaybackOutcome.Stopped, result.Outcome);
    }

    [Fact]
    public async Task ALaterLoadReplacesTheEarlierOne()
    {
        if (LibMpvMissing) return;

        using var engine = new MpvEngine("no", 100, headless: true);
        var first = engine.LoadAsync(Test("av://lavfi:testsrc=duration=60:size=64x64:rate=25"));
        await Task.Delay(500);

        var second = await engine.LoadAsync(Test("av://lavfi:testsrc=duration=0.8:size=64x64:rate=25")).WaitAsync(TimeSpan.FromSeconds(20));
        var firstResult = await first.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(PlaybackOutcome.Stopped, firstResult.Outcome);
        Assert.Equal(PlaybackOutcome.Finished, second.Outcome);
    }

    [Fact]
    public async Task PauseSeekAndVolumeAreApplied()
    {
        if (LibMpvMissing) return;

        using var engine = new MpvEngine("no", 100, headless: true);
        var task = engine.LoadAsync(Test("av://lavfi:testsrc=duration=60:size=64x64:rate=25"));
        await Task.Delay(800);

        engine.SetPaused(true);
        engine.SetVolume(40);
        engine.SeekTo(30);
        await Task.Delay(800);

        var state = engine.State;
        Assert.True(state.Paused);
        Assert.Equal(40, state.Volume);
        Assert.True(state.PositionSeconds > 25);

        engine.Stop();
        await task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task StartsFromTheRequestedPosition()
    {
        if (LibMpvMissing) return;

        using var engine = new MpvEngine("no", 100, headless: true);
        var task = engine.LoadAsync(Test("av://lavfi:testsrc=duration=60:size=64x64:rate=25", start: 20));
        await Task.Delay(1000);

        Assert.True(engine.State.PositionSeconds >= 19.5);

        engine.Stop();
        await task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void StartsInTheModeTheWindowUses()
    {
        if (LibMpvMissing) return;

        // The real (non-headless) player: libmpv's own render output, waiting for a window to draw into.
        using var engine = new MpvEngine("auto-copy", 90);

        Assert.False(engine.HasRenderContext);
        Assert.Equal(90, engine.State.Volume);
    }

    [Fact]
    public void KeepsAnLogOfWhatMpvSays()
    {
        if (LibMpvMissing) return;

        using var engine = new MpvEngine("no", 100, headless: true);
        var lines = new List<string>();
        engine.LogMessage += l => { lock (lines) lines.Add(l); };

        var result = engine.LoadAsync(new MpvLoad("/definitely/not/here.mkv", [])).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();

        Assert.Equal(PlaybackOutcome.LoadFailed, result.Outcome);
        // mpv's log messages travel on their own queue, so the last ones can land just after the "load failed" event.
        for (var i = 0; i < 40 && engine.RecentLog.Count == 0; i++) Thread.Sleep(50);

        lock (lines) Assert.True(lines.Count > 0);
        Assert.True(engine.RecentLog.Count > 0);
    }
}
