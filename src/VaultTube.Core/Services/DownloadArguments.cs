using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>Builds the yt-dlp command line for a download. Pure logic, easy to unit test.</summary>
public static partial class DownloadArguments
{
    public const string OutputTemplate = "%(title).150B [%(id)s].%(ext)s";

    public static IReadOnlyList<string> Build(string url, DownloadOptions options)
    {
        var args = new List<string>
        {
            "--newline",       // one progress line per update, so we can parse them
            "--no-playlist",
            "--no-warnings",
            "-N", "4",         // download 4 fragments at once (much faster for YouTube's DASH streams)
            "-P", options.OutputDir,
            "-o", SafeTemplate(options.FilenameTemplate),
            "--embed-metadata"
        };

        if (options.Preset == DownloadPreset.AudioOnly)
        {
            args.Add("-x");
            args.Add("-f");
            args.Add("ba/b");
        }
        else
        {
            args.Add("-f");
            args.Add(VideoFormat(options));

            var sort = SortFields(options);
            if (sort is not null)
            {
                args.Add("-S");
                args.Add(sort);
            }

            args.Add("--merge-output-format");
            args.Add(options.Preset == DownloadPreset.CompatibleMp4 ? "mp4" : "mkv");
        }

        // Prefer one audio language when a video has several (yt-dlp otherwise prefers the original track).
        if (AudioLanguageOption.PrimaryCode(options.AudioLanguage) is { } language && AudioLanguageOption.IsValidCode(language))
        {
            args.Add("-S");
            args.Add("lang:" + language);
        }

        if (options.EmbedThumbnail)
        {
            args.Add("--embed-thumbnail");
            args.Add("--convert-thumbnails");
            args.Add("jpg");
        }

        // "--" ends option parsing so the URL can never be read as a yt-dlp flag.
        args.Add("--");
        args.Add(url);
        return args;
    }

    /// <summary>
    /// Checks a user's filename template. Only a short list of yt-dlp fields is allowed, plus plain letters, digits,
    /// spaces and - _ . [ ] ( ). Anything else (a path separator, another field, a shell-ish character) means the
    /// default template is used, so a template can never write outside the downloads folder. ".%(ext)s" is added when missing.
    /// </summary>
    public static string SafeTemplate(string? template)
    {
        var text = (template ?? "").Trim();
        if (text.Length == 0 || text.Length > 200 || !TemplatePattern().IsMatch(text)) return OutputTemplate;
        if (text.Contains("..", StringComparison.Ordinal)) return OutputTemplate;
        return text.Contains("%(ext)s", StringComparison.Ordinal) ? text : text + ".%(ext)s";
    }

    [System.Text.RegularExpressions.GeneratedRegex(
        @"^(?:%\((?:title|id|channel|uploader|upload_date|height|fps)(?:\.\d{1,3}B)?\)s|%\(ext\)s|[\p{L}\p{N} _\-\.\[\]\(\)])+$")]
    private static partial System.Text.RegularExpressions.Regex TemplatePattern();

    internal static string VideoFormat(DownloadOptions options)
    {
        switch (options.Preset)
        {
            case DownloadPreset.Up1080:
                return Capped(1080);

            case DownloadPreset.Up720:
                return Capped(720);

            case DownloadPreset.CompatibleMp4:
                // H.264 + AAC so the file plays almost everywhere; falls back to anything capped at 1080p.
                return "bv*[vcodec^=avc1][height<=?1080]+ba[ext=m4a]/b[ext=mp4][height<=?1080]/" + Capped(1080);

            default:
                return options.MaxHeight is { } max ? Capped(max) : "bv*+ba/b";
        }
    }

    /// <summary>Only the "best" presets honour the codec preference; the others fix their own codecs.</summary>
    internal static string? SortFields(DownloadOptions options)
    {
        if (options.Preset == DownloadPreset.CompatibleMp4) return null;

        var codec = options.Codec switch
        {
            CodecPreference.Av1 => "av01",
            CodecPreference.Vp9 => "vp9",
            CodecPreference.H264 => "h264",
            _ => null
        };

        // "res,fps" keep resolution and frame rate ahead of codec, so a codec preference never costs quality.
        return codec is null ? null : $"res,fps,vcodec:{codec}";
    }

    private static string Capped(int height) =>
        $"bv*[height<=?{height}]+ba/b[height<=?{height}]";
}
