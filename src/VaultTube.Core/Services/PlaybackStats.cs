using System.Globalization;

namespace VaultTube.Core.Services;

/// <summary>Turns mpv properties into the lines of the "stats for nerds" overlay.</summary>
public static class PlaybackStats
{
    /// <summary>Reads what is known through <paramref name="get"/> (an mpv property reader) and returns display lines.</summary>
    public static IReadOnlyList<string> Read(Func<string, string?> get)
    {
        var lines = new List<string>();

        var width = Number(get("video-params/w"));
        var height = Number(get("video-params/h"));
        if (width <= 0 || height <= 0)
            return ["Waiting for the video to start..."]; // nothing decoded yet, so "decoder" would be a guess

        lines.Add($"Resolution   {width:0} x {height:0}");

        var fps = Number(get("container-fps"));
        if (fps <= 0) fps = Number(get("estimated-vf-fps"));
        if (fps > 0) lines.Add($"Frame rate   {fps.ToString("0.##", CultureInfo.InvariantCulture)} fps");

        var video = Text(get("video-format"));
        var videoBitrate = Number(get("video-bitrate"));
        if (video is not null || videoBitrate > 0)
            lines.Add("Video        " + string.Join(" · ", new[] { video?.ToUpperInvariant(), Bitrate(videoBitrate) }.Where(x => x is not null)));

        var audio = Text(get("audio-codec-name"));
        var audioBitrate = Number(get("audio-bitrate"));
        if (audio is not null || audioBitrate > 0)
            lines.Add("Audio        " + string.Join(" · ", new[] { audio, Bitrate(audioBitrate) }.Where(x => x is not null)));

        var decoder = Text(get("hwdec-current"));
        lines.Add("Decoder      " + (decoder is null ? "software" : decoder));
        if (decoder is null)
        {
            lines.Add("Hardware decoding isn't active. Try Settings > Player > Decoder;");
            lines.Add("the reason is in player.log (lines with hwdec, nvdec, vaapi).");
        }

        var dropped = Number(get("frame-drop-count")) + Number(get("decoder-frame-drop-count"));
        lines.Add($"Dropped      {dropped:0} frames");

        var cache = Number(get("demuxer-cache-duration"));
        if (cache > 0) lines.Add($"Buffer       {cache:0} s ahead");

        return lines;
    }

    private static double Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : 0;

    private static string? Text(string? text) =>
        string.IsNullOrWhiteSpace(text) || text == "no" ? null : text.Trim();

    private static string? Bitrate(double bitsPerSecond) =>
        bitsPerSecond <= 0 ? null
        : bitsPerSecond >= 1_000_000 ? (bitsPerSecond / 1_000_000).ToString("0.0", CultureInfo.InvariantCulture) + " Mbps"
        : (bitsPerSecond / 1000).ToString("0", CultureInfo.InvariantCulture) + " kbps";
}
