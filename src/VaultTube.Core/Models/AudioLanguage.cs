using System.Text.RegularExpressions;

namespace VaultTube.Core.Models;

/// <summary>A language the audio track can be chosen in. A null code means "original (as uploaded)".</summary>
public sealed record AudioLanguageOption(string? Code, string Label)
{
    public override string ToString() => Label;

    public static readonly AudioLanguageOption Original = new(null, "Original (as uploaded)");

    /// <summary>Languages offered as the default in Settings.</summary>
    public static IReadOnlyList<AudioLanguageOption> Common { get; } =
    [
        Original,
        new("en", "English"),
        new("es", "Spanish"),
        new("fr", "French"),
        new("de", "German"),
        new("pt", "Portuguese"),
        new("it", "Italian"),
        new("nl", "Dutch"),
        new("pl", "Polish"),
        new("ru", "Russian"),
        new("uk", "Ukrainian"),
        new("tr", "Turkish"),
        new("ar", "Arabic"),
        new("hi", "Hindi"),
        new("id", "Indonesian"),
        new("ja", "Japanese"),
        new("ko", "Korean"),
        new("zh", "Chinese")
    ];

    private static readonly Regex CodePattern = new("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})?$", RegexOptions.Compiled);

    /// <summary>True for codes such as "en", "es-US" or "fil"; anything else is ignored rather than passed on.</summary>
    public static bool IsValidCode(string? code) => code is not null && CodePattern.IsMatch(code);

    /// <summary>"es-US" becomes "es"; the part before the first dash or underscore, in lower case.</summary>
    public static string? PrimaryCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var primary = code.Trim().Split('-', '_')[0].ToLowerInvariant();
        return primary.Length is >= 2 and <= 3 ? primary : null;
    }

    /// <summary>A readable name for a language code, falling back to the code itself.</summary>
    public static string NameFor(string code)
    {
        var known = Common.FirstOrDefault(o => o.Code == PrimaryCode(code));
        if (known is not null) return known.Label;

        try
        {
            var name = System.Globalization.CultureInfo.GetCultureInfo(PrimaryCode(code) ?? code).EnglishName;
            return string.IsNullOrWhiteSpace(name) ? code : name;
        }
        catch (Exception)
        {
            return code;
        }
    }
}
