using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>Pure logic for choosing which yt-dlp formats to play. No I/O, easy to unit test.</summary>
public static class FormatSelector
{
    /// <summary>
    /// Picks the best video-only stream: highest resolution, then highest fps, then codec rank, then bitrate.
    /// If a specific codec is preferred and available, only that codec is considered (so H.264 stays H.264
    /// even though VP9/AV1 offer higher resolutions); otherwise it falls back to all codecs.
    /// </summary>
    public static StreamFormat? PickVideo(
        IEnumerable<StreamFormat> formats,
        CodecPreference preference = CodecPreference.Auto,
        int? maxHeight = null)
    {
        var candidates = formats
            .Where(f => f.HasVideo && !f.HasAudio && !string.IsNullOrEmpty(f.Url))
            .Where(f => maxHeight is null || (f.Height ?? 0) <= maxHeight)
            .ToList();

        candidates = PreferHttps(candidates);
        if (candidates.Count == 0) return null;

        if (preference != CodecPreference.Auto)
        {
            var wanted = ToCodec(preference);
            var matching = candidates.Where(f => f.Codec == wanted).ToList();
            if (matching.Count > 0) candidates = matching;
        }

        return candidates
            .OrderByDescending(f => f.Height ?? 0)
            .ThenByDescending(f => f.Fps ?? 0)
            .ThenBy(f => AutoRank(f.Codec))
            .ThenByDescending(f => f.Tbr ?? 0)
            .First();
    }

    /// <summary>Picks the highest-bitrate audio-only stream.</summary>
    public static StreamFormat? PickAudio(IEnumerable<StreamFormat> formats)
    {
        var candidates = formats
            .Where(f => f.HasAudio && !f.HasVideo && !string.IsNullOrEmpty(f.Url))
            .ToList();

        return PreferHttps(candidates)
            .OrderByDescending(f => f.Tbr ?? 0)
            .FirstOrDefault();
    }

    /// <summary>Fallback for sites that only offer combined audio+video streams.</summary>
    public static StreamFormat? PickCombined(IEnumerable<StreamFormat> formats, int? maxHeight = null)
    {
        var candidates = formats
            .Where(f => f.HasVideo && f.HasAudio && !string.IsNullOrEmpty(f.Url))
            .Where(f => maxHeight is null || (f.Height ?? 0) <= maxHeight)
            .ToList();

        return PreferHttps(candidates)
            .OrderByDescending(f => f.Height ?? 0)
            .ThenByDescending(f => f.Fps ?? 0)
            .ThenByDescending(f => f.Tbr ?? 0)
            .FirstOrDefault();
    }

    private static List<StreamFormat> PreferHttps(List<StreamFormat> formats)
    {
        var https = formats
            .Where(f => string.Equals(f.Protocol, "https", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return https.Count > 0 ? https : formats;
    }

    private static VideoCodec ToCodec(CodecPreference p) => p switch
    {
        CodecPreference.Av1 => VideoCodec.Av1,
        CodecPreference.Vp9 => VideoCodec.Vp9,
        CodecPreference.H264 => VideoCodec.H264,
        _ => VideoCodec.Unknown
    };

    private static int AutoRank(VideoCodec codec) => codec switch
    {
        VideoCodec.Vp9 => 0,
        VideoCodec.Av1 => 1,
        VideoCodec.H264 => 2,
        _ => 3
    };
}
