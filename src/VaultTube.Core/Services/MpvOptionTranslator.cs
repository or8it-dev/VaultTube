using VaultTube.Core.Mpv;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>
/// Turns a playback request into what the embedded player needs. The command-line builders already know
/// how to describe a request to mpv; this reuses them so the embedded player and the mpv window always
/// agree, and drops the options that only make sense for a window of mpv's own.
/// </summary>
public static class MpvOptionTranslator
{
    /// <summary>Options for mpv's own window, or ones the embedded player sets itself.</summary>
    private static readonly HashSet<string> NotForEmbedded = new(StringComparer.Ordinal)
    {
        "force-window", "title", "force-media-title", "video-sync", "interpolation", "tscale", "hwdec",
        "start", "osd-playing-msg", "osd-playing-msg-duration", "osd-font-size", "osd-border-size",
        "osd-duration", "osd-on-seek", "cursor-autohide", "autofit", "autofit-larger"
    };

    public static MpvLoad ForStreams(PlaybackRequest request) =>
        ToLoad(MpvPlayerService.BuildArguments(request with { StartSeconds = null }, SmoothnessMode.Off), request.StartSeconds);

    public static MpvLoad ForFallback(YtdlFallbackRequest request) =>
        ToLoad(MpvPlayerService.BuildFallbackArguments(request with { StartSeconds = null }, SmoothnessMode.Off), request.StartSeconds);

    /// <summary>Splits command-line style arguments into mpv options and the URL (everything after "--").</summary>
    internal static MpvLoad ToLoad(IReadOnlyList<string> args, double? startSeconds)
    {
        var options = new List<KeyValuePair<string, string>>();
        string? url = null;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                url = i + 1 < args.Count ? args[i + 1] : null;
                break;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal)) continue;

            var body = arg[2..];
            var equals = body.IndexOf('=');
            var name = equals < 0 ? body : body[..equals];
            var value = equals < 0 ? "yes" : body[(equals + 1)..];

            var baseName = name.EndsWith("-append", StringComparison.Ordinal) ? name[..^"-append".Length] : name;
            if (NotForEmbedded.Contains(baseName)) continue;

            // The command line accepts --audio-file; libmpv only knows the list option behind it.
            if (name == "audio-file") name = "audio-files-append";

            options.Add(new KeyValuePair<string, string>(name, value));
        }

        return new MpvLoad(url ?? throw new ArgumentException("The arguments have no URL."), options, startSeconds);
    }
}
