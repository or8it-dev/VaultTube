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
        var candidates = VideoCandidates(formats, preference, maxHeight);
        if (candidates.Count == 0) return null;

        return candidates
            .OrderByDescending(f => f.Height ?? 0)
            .ThenByDescending(f => f.Fps ?? 0)
            .ThenBy(f => AutoRank(f.Codec))
            .ThenByDescending(f => f.Tbr ?? 0)
            .First();
    }

    /// <summary>
    /// One entry per resolution + fps combination (the best codec/bitrate for each), highest quality first.
    /// Feeds the quality dropdown.
    /// </summary>
    public static IReadOnlyList<StreamFormat> ListVideoOptions(
        IEnumerable<StreamFormat> formats,
        CodecPreference preference = CodecPreference.Auto,
        int? maxHeight = null)
    {
        return VideoCandidates(formats, preference, maxHeight)
            .GroupBy(f => (Height: f.Height ?? 0, Fps: (int)Math.Round(f.Fps ?? 0)))
            .Select(g => g
                .OrderBy(f => AutoRank(f.Codec))
                .ThenByDescending(f => f.Tbr ?? 0)
                .First())
            .OrderByDescending(f => f.Height ?? 0)
            .ThenByDescending(f => f.Fps ?? 0)
            .ToList();
    }

    /// <summary>
    /// Picks the highest-bitrate audio-only stream. When <paramref name="matchWith"/> is given (the chosen
    /// video stream), audio that uses the same User-Agent is preferred: mpv sends one User-Agent for both
    /// streams, and YouTube can reject a stream whose User-Agent belongs to a different client.
    /// </summary>
    public static StreamFormat? PickAudio(IEnumerable<StreamFormat> formats, StreamFormat? matchWith = null, string? language = null)
    {
        var candidates = formats
            .Where(f => f.HasAudio && !f.HasVideo && !string.IsNullOrEmpty(f.Url))
            .ToList();

        candidates = ForLanguage(candidates, language);

        if (matchWith?.UserAgent is { } userAgent)
        {
            var sameClient = candidates
                .Where(f => string.Equals(f.UserAgent, userAgent, StringComparison.Ordinal))
                .ToList();
            if (sameClient.Count > 0) candidates = sameClient;
        }

        return PreferHttps(candidates)
            .OrderByDescending(f => f.Tbr ?? 0)
            .FirstOrDefault();
    }

    /// <summary>
    /// Narrows audio streams to one language. With a language, tracks in that language win when the video has
    /// any. Otherwise (or when it has none) the uploader's original track wins, then the default track, so a
    /// video with auto-dubbed audio doesn't pick whichever dub happens to have the highest bitrate.
    /// </summary>
    internal static List<StreamFormat> ForLanguage(List<StreamFormat> candidates, string? language)
    {
        var wanted = AudioLanguageOption.PrimaryCode(language);
        if (wanted is not null)
        {
            var inLanguage = candidates
                .Where(f => AudioLanguageOption.PrimaryCode(f.Language) == wanted)
                .ToList();

            if (inLanguage.Count > 0)
            {
                // If several tracks share a language (say original and dubbed), the original comes first.
                var originalInLanguage = inLanguage.Where(f => f.IsOriginalAudio).ToList();
                return originalInLanguage.Count > 0 ? originalInLanguage : inLanguage;
            }
        }

        var original = candidates.Where(f => f.IsOriginalAudio).ToList();
        if (original.Count > 0) return original;

        var defaults = candidates.Where(f => f.IsDefaultAudio).ToList();
        return defaults.Count > 0 ? defaults : candidates;
    }

    /// <summary>The audio languages a video offers, one entry per language, in a stable order. Empty when it reports none.</summary>
    public static IReadOnlyList<AudioLanguageOption> ListAudioLanguages(IEnumerable<StreamFormat> formats)
    {
        return formats
            .Where(f => f.HasAudio && !f.HasVideo && !string.IsNullOrEmpty(f.Url))
            .Select(f => AudioLanguageOption.PrimaryCode(f.Language))
            .Where(code => code is not null)
            .Select(code => code!)
            .Distinct()
            .OrderBy(code => AudioLanguageOption.NameFor(code), StringComparer.CurrentCultureIgnoreCase)
            .Select(code => new AudioLanguageOption(code, AudioLanguageOption.NameFor(code)))
            .ToList();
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

    private static List<StreamFormat> VideoCandidates(
        IEnumerable<StreamFormat> formats,
        CodecPreference preference,
        int? maxHeight)
    {
        var candidates = formats
            .Where(f => f.HasVideo && !f.HasAudio && !string.IsNullOrEmpty(f.Url))
            .Where(f => maxHeight is null || (f.Height ?? 0) <= maxHeight)
            .ToList();

        candidates = PreferHttps(candidates);

        if (preference != CodecPreference.Auto && candidates.Count > 0)
        {
            var wanted = ToCodec(preference);
            var matching = candidates.Where(f => f.Codec == wanted).ToList();
            if (matching.Count > 0) candidates = matching;
        }

        return candidates;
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
