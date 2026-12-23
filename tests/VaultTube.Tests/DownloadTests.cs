using VaultTube.Core.Models;
using VaultTube.Core.Services;
using Xunit;

namespace VaultTube.Tests;

public class DownloadTests
{
    private static string ValueAfter(IReadOnlyList<string> args, string flag)
    {
        var index = args.ToList().IndexOf(flag);
        Assert.True(index >= 0 && index + 1 < args.Count);
        return args[index + 1];
    }

    // ---------------------------------------------------------------- command line

    [Fact]
    public void BestPresetMergesToMkvAndEndsWithTheUrl()
    {
        var args = DownloadArguments.Build("https://www.youtube.com/watch?v=abc123DEF45", new DownloadOptions("/dl"));

        Assert.Equal("bv*+ba/b", ValueAfter(args, "-f"));
        Assert.Equal("mkv", ValueAfter(args, "--merge-output-format"));
        Assert.Equal("/dl", ValueAfter(args, "-P"));
        Assert.Equal(DownloadArguments.OutputTemplate, ValueAfter(args, "-o"));
        Assert.Contains("--embed-metadata", args);
        Assert.Equal("--", args[^2]);
        Assert.Equal("https://www.youtube.com/watch?v=abc123DEF45", args[^1]);
    }

    [Fact]
    public void ResolutionPresetsCapTheHeight()
    {
        var p1080 = DownloadArguments.Build("u", new DownloadOptions("/dl", DownloadPreset.Up1080));
        var p720 = DownloadArguments.Build("u", new DownloadOptions("/dl", DownloadPreset.Up720));

        Assert.Equal("bv*[height<=?1080]+ba/b[height<=?1080]", ValueAfter(p1080, "-f"));
        Assert.Equal("bv*[height<=?720]+ba/b[height<=?720]", ValueAfter(p720, "-f"));
    }

    [Fact]
    public void BestPresetHonoursTheMaxHeightSetting()
    {
        var args = DownloadArguments.Build("u", new DownloadOptions("/dl", MaxHeight: 1440));

        Assert.Equal("bv*[height<=?1440]+ba/b[height<=?1440]", ValueAfter(args, "-f"));
    }

    [Fact]
    public void CompatiblePresetMakesAnMp4WithH264()
    {
        var args = DownloadArguments.Build("u", new DownloadOptions("/dl", DownloadPreset.CompatibleMp4, CodecPreference.Av1));

        Assert.Contains("avc1", ValueAfter(args, "-f"));
        Assert.Equal("mp4", ValueAfter(args, "--merge-output-format"));
        Assert.DoesNotContain("-S", args); // fixes its own codec, so the codec setting is ignored
    }

    [Fact]
    public void AudioOnlyExtractsWithoutMerging()
    {
        var args = DownloadArguments.Build("u", new DownloadOptions("/dl", DownloadPreset.AudioOnly));

        Assert.Contains("-x", args);
        Assert.Equal("ba/b", ValueAfter(args, "-f"));
        Assert.DoesNotContain("--merge-output-format", args);
    }

    [Theory]
    [InlineData(CodecPreference.Vp9, "res,fps,vcodec:vp9")]
    [InlineData(CodecPreference.Av1, "res,fps,vcodec:av01")]
    [InlineData(CodecPreference.H264, "res,fps,vcodec:h264")]
    public void CodecPreferenceSortsAfterResolutionAndFps(CodecPreference codec, string expectedSort)
    {
        var args = DownloadArguments.Build("u", new DownloadOptions("/dl", DownloadPreset.Best, codec));

        Assert.Equal(expectedSort, ValueAfter(args, "-S"));
    }

    [Fact]
    public void AutoCodecAddsNoSortAndThumbnailsAreOptIn()
    {
        var plain = DownloadArguments.Build("u", new DownloadOptions("/dl"));
        var withThumb = DownloadArguments.Build("u", new DownloadOptions("/dl", EmbedThumbnail: true));

        Assert.DoesNotContain("-S", plain);
        Assert.DoesNotContain("--embed-thumbnail", plain);
        Assert.Contains("--embed-thumbnail", withThumb);
        Assert.Equal("jpg", ValueAfter(withThumb, "--convert-thumbnails"));
    }

    // ---------------------------------------------------------------- progress parsing

    [Fact]
    public void ParsesAProgressLine()
    {
        var p = DownloadProgressParser.Parse("[download]  12.3% of   98.76MiB at    5.00MiB/s ETA 00:17")!;

        Assert.Equal(12.3, p.Percent);
        Assert.Equal("5.00MiB/s", p.Speed);
        Assert.Equal("00:17", p.Eta);
    }

    [Fact]
    public void ParsesProgressWithEstimatedSizeAndFragments()
    {
        var p = DownloadProgressParser.Parse("[download]   4.5% of ~ 1.20GiB at  12.34MiB/s ETA 01:23 (frag 3/80)")!;

        Assert.Equal(4.5, p.Percent);
        Assert.Equal("12.34MiB/s", p.Speed);
        Assert.Equal("01:23", p.Eta);
    }

    [Fact]
    public void ParsesAFinishedLineWithoutSpeedOrEta()
    {
        var p = DownloadProgressParser.Parse("[download] 100% of   98.76MiB in 00:00:19 at 5.07MiB/s")!;

        Assert.Equal(100.0, p.Percent);
        Assert.Equal("5.07MiB/s", p.Speed);
        Assert.Null(p.Eta);
    }

    [Fact]
    public void ParsesUnknownSpeedAndEta()
    {
        var p = DownloadProgressParser.Parse("[download]   0.0% of ~ 50.00MiB at Unknown B/s ETA Unknown")!;

        Assert.Equal(0.0, p.Percent);
        Assert.Null(p.Speed);
        Assert.Equal("Unknown", p.Eta);
    }

    [Fact]
    public void ParsesFileLines()
    {
        Assert.Equal("/dl/Video [abc].f315.webm",
            DownloadProgressParser.Parse("[download] Destination: /dl/Video [abc].f315.webm")!.Destination);

        Assert.Equal("/dl/Video [abc].mkv",
            DownloadProgressParser.Parse("[Merger] Merging formats into \"/dl/Video [abc].mkv\"")!.FinalFile);

        Assert.Equal("/dl/Song [abc].opus",
            DownloadProgressParser.Parse("[ExtractAudio] Destination: /dl/Song [abc].opus")!.FinalFile);

        var already = DownloadProgressParser.Parse("[download] /dl/Video [abc].mkv has already been downloaded")!;
        Assert.Equal("/dl/Video [abc].mkv", already.FinalFile);
        Assert.Equal(100.0, already.Percent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[youtube] abc: Downloading webpage")]
    [InlineData("[info] Downloading 1 format(s): 315+251")]
    public void IgnoresOtherLines(string line)
    {
        Assert.Null(DownloadProgressParser.Parse(line));
    }

    [Fact]
    public void ApplyTracksPartsAndTheFinalFile()
    {
        var job = new DownloadJob { Url = "u", Title = "T", Options = new DownloadOptions("/dl") };

        DownloadQueue.Apply(job, DownloadProgressParser.Parse("[download] Destination: /dl/v.f315.webm")!);
        DownloadQueue.Apply(job, DownloadProgressParser.Parse("[download]  50.0% of 10.00MiB at 1.00MiB/s ETA 00:05")!);
        Assert.Equal(1, job.Part);
        Assert.Equal(50.0, job.Percent);

        DownloadQueue.Apply(job, DownloadProgressParser.Parse("[download] Destination: /dl/v.f251.webm")!);
        Assert.Equal(2, job.Part);
        Assert.Equal(0.0, job.Percent);

        DownloadQueue.Apply(job, DownloadProgressParser.Parse("[Merger] Merging formats into \"/dl/v.mkv\"")!);
        Assert.Equal("/dl/v.mkv", job.FilePath);
    }

    // ---------------------------------------------------------------- queue with a fake yt-dlp (Linux/macOS only)

    private static string WriteFakeYtDlp(string directory, string body)
    {
        var path = Path.Combine(directory, "fake-yt-dlp");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static async Task<DownloadJob> RunToEndAsync(DownloadQueue queue, DownloadJob job)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!job.IsFinished && DateTime.UtcNow < deadline)
            await Task.Delay(50);

        Assert.True(job.IsFinished);
        return job;
    }

    [Fact]
    public async Task QueueRunsAFakeYtDlpAndReportsCompletion()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = Directory.CreateTempSubdirectory("vaulttube-test").FullName;
        var script = WriteFakeYtDlp(dir, """
            echo "[download] Destination: /dl/v.f315.webm"
            echo "[download]  50.0% of 10.00MiB at 1.00MiB/s ETA 00:05"
            echo "[download] Destination: /dl/v.f251.webm"
            echo "[Merger] Merging formats into \"/dl/v.mkv\""
            """);

        using var queue = new DownloadQueue(script);
        var job = queue.Enqueue("abc123DEF45", "Fake", new DownloadOptions(Path.Combine(dir, "out")));
        await RunToEndAsync(queue, job);

        Assert.Equal(DownloadState.Completed, job.State);
        Assert.Equal("/dl/v.mkv", job.FilePath);
        Assert.Equal(2, job.Part);
        Assert.Equal(100.0, job.Percent);
        Assert.True(Directory.Exists(Path.Combine(dir, "out")));
    }

    [Fact]
    public async Task QueueReportsAFriendlyErrorWhenYtDlpFails()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = Directory.CreateTempSubdirectory("vaulttube-test").FullName;
        var script = WriteFakeYtDlp(dir, "echo 'ERROR: [youtube] abc: Private video. Sign in' >&2\nexit 1");

        using var queue = new DownloadQueue(script);
        var job = queue.Enqueue("abc123DEF45", "Fake", new DownloadOptions(Path.Combine(dir, "out")));
        await RunToEndAsync(queue, job);

        Assert.Equal(DownloadState.Failed, job.State);
        Assert.Contains("private", job.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CancellingARunningJobKillsItAndMarksItCancelled()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = Directory.CreateTempSubdirectory("vaulttube-test").FullName;
        var script = WriteFakeYtDlp(dir, "echo \"[download] Destination: /dl/v.webm\"\nsleep 30");

        using var queue = new DownloadQueue(script);
        var job = queue.Enqueue("abc123DEF45", "Fake", new DownloadOptions(Path.Combine(dir, "out")));

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (job.Part == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(50);

        queue.Cancel(job);
        await RunToEndAsync(queue, job);

        Assert.Equal(DownloadState.Cancelled, job.State);
    }

    [Fact]
    public async Task CancellingAQueuedJobSkipsItAndTheNextOneStillRuns()
    {
        if (OperatingSystem.IsWindows()) return;

        var dir = Directory.CreateTempSubdirectory("vaulttube-test").FullName;
        var script = WriteFakeYtDlp(dir, "sleep 1\necho \"[Merger] Merging formats into \\\"/dl/x.mkv\\\"\"");

        using var queue = new DownloadQueue(script);
        var options = new DownloadOptions(Path.Combine(dir, "out"));
        var first = queue.Enqueue("abc123DEF45", "First", options);
        var second = queue.Enqueue("abc123DEF46", "Second", options);
        var third = queue.Enqueue("abc123DEF47", "Third", options);

        queue.Cancel(second);

        await RunToEndAsync(queue, first);
        await RunToEndAsync(queue, third);

        Assert.Equal(DownloadState.Completed, first.State);
        Assert.Equal(DownloadState.Cancelled, second.State);
        Assert.Equal(DownloadState.Completed, third.State);
    }

    [Fact]
    public async Task MissingYtDlpFailsTheJobInsteadOfCrashing()
    {
        using var queue = new DownloadQueue("/definitely/not/here/yt-dlp");
        var job = queue.Enqueue("abc123DEF45", "Fake", new DownloadOptions(Path.Combine(Path.GetTempPath(), "vt-missing")));
        await RunToEndAsync(queue, job);

        Assert.Equal(DownloadState.Failed, job.State);
        Assert.Contains("Could not start yt-dlp", job.Error!);
    }
}
