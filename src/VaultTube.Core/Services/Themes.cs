using System.Globalization;

namespace VaultTube.Core.Services;

/// <summary>
/// One colour theme. Colours are "#RRGGBB". <see cref="Blue"/> fills buttons and selected rows,
/// <see cref="Highlight"/> is the brighter accent (hover, selected tab, progress). Grey1 to Grey3 go from the
/// strongest surface (borders, hover) to the page background. <see cref="Overlay"/> is the floating bar over
/// the video; it stays dark in every theme because it sits on top of the picture.
/// </summary>
public sealed record AppTheme(
    string Id,
    string Name,
    bool IsLight,
    string Blue,
    string Highlight,
    string Grey1,
    string Grey2,
    string Grey3,
    string Deep,
    string WindowTop,
    string WindowBottom,
    string Text,
    string TextSoft,
    string TextDim,
    string Overlay)
{
    /// <summary>Text drawn on <see cref="Blue"/> and <see cref="Highlight"/> (buttons, selected tab).</summary>
    public string OnAccent => "#FFFFFF";
}

public static class ThemeCatalog
{
    public const string DefaultId = "vaulttube-dark";

    public static IReadOnlyList<AppTheme> All { get; } =
    [
        new("vaulttube-dark", "VaultTube Dark", false,
            "#2E5799", "#6684FA", "#515152", "#3F4145", "#303236", "#26282C", "#35373C", "#26282C",
            "#F2F4F8", "#C4C8D2", "#9AA0AC", "#303236"),
        new("vaulttube-light", "VaultTube Light", true,
            "#2E5799", "#3F63D9", "#C9CFDB", "#E2E6EE", "#F1F3F8", "#FFFFFF", "#F7F8FB", "#E9ECF3",
            "#1D2433", "#3D465A", "#5C6678", "#303236"),
        new("midnight", "Midnight", false,
            "#2D4FA8", "#6C8CFF", "#2F3A5C", "#232C48", "#171E36", "#10152A", "#1B2342", "#0E1226",
            "#EEF1FF", "#BCC6EA", "#8E9AC4", "#171E36"),
        new("amoled", "AMOLED Black", false,
            "#2A55B8", "#5F8BFF", "#2A2A2C", "#161618", "#0A0A0B", "#000000", "#0B0B0C", "#000000",
            "#F5F5F7", "#C9CBD1", "#8F929C", "#0A0A0B"),
        new("nord", "Nord", false,
            "#4C6A92", "#6A97A6", "#4C566A", "#434C5E", "#3B4252", "#2E3440", "#3B4252", "#2E3440",
            "#ECEFF4", "#D8DEE9", "#A5AEC1", "#3B4252"),
        new("dracula", "Dracula", false,
            "#6B4FB5", "#9E7BD1", "#4A4D63", "#383A4D", "#282A36", "#1E1F29", "#2E3040", "#1E1F29",
            "#F8F8F2", "#CBCDE0", "#9A9DB8", "#282A36"),
        new("solarized-dark", "Solarized Dark", false,
            "#1F6F8B", "#2AA1C0", "#0F4A57", "#0B3E4B", "#073642", "#002B36", "#07404E", "#002B36",
            "#EEE8D5", "#C2C0B2", "#93A1A1", "#073642"),
        new("solarized-light", "Solarized Light", true,
            "#1F6F8B", "#268BB5", "#D3CBB2", "#EEE8D5", "#FDF6E3", "#FFFBEB", "#FDF6E3", "#F1EAD3",
            "#073642", "#3E5A62", "#586E75", "#073642"),
        new("forest", "Forest", false,
            "#2E7D4F", "#3C9E69", "#3E5446", "#324639", "#26372D", "#1B2920", "#2B3E32", "#1B2920",
            "#EAF5EE", "#BCD3C4", "#8FAA99", "#26372D"),
        new("rose", "Rose", false,
            "#A6325A", "#E06189", "#5A3A47", "#48303A", "#382530", "#2B1B24", "#43293A", "#2B1B24",
            "#FBEFF3", "#DDBFCB", "#B093A1", "#382530"),
        new("sunset", "Sunset", false,
            "#B5551D", "#C6783C", "#5C4636", "#493829", "#3A2C21", "#2C2018", "#46342A", "#2C2018",
            "#FBF1E8", "#E0C9B4", "#B39C88", "#3A2C21"),
        new("ocean", "Ocean", false,
            "#17718A", "#2D98AA", "#2F5560", "#254651", "#1B3640", "#12272F", "#203F4A", "#12272F",
            "#E9F7FA", "#B5D5DD", "#87AAB4", "#1B3640"),
        new("paper", "Paper", true,
            "#8A4B22", "#C0662B", "#D9CDB9", "#EADFCB", "#F6EFE1", "#FFFAF0", "#FAF4E8", "#EFE6D3",
            "#2A2118", "#54473A", "#7A6B5B", "#2A2118"),
        new("sky", "Sky", true,
            "#1B67B8", "#2F8BEA", "#BFD6EC", "#DCE9F6", "#EDF4FB", "#FFFFFF", "#F4F9FE", "#E2EEF9",
            "#10263F", "#35506E", "#58718C", "#16304D")
    ];

    public static AppTheme Default => All[0];

    /// <summary>The theme with this id, or the default one when the id is missing or unknown.</summary>
    public static AppTheme Find(string? id) =>
        All.FirstOrDefault(t => string.Equals(t.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Default;
}

/// <summary>WCAG contrast maths, used by the tests to keep every theme readable.</summary>
public static class ColorMath
{
    public static bool TryParse(string? hex, out (int R, int G, int B) rgb)
    {
        rgb = default;
        if (hex is not { Length: 7 } || hex[0] != '#') return false;
        if (!int.TryParse(hex.AsSpan(1, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        rgb = ((v >> 16) & 255, (v >> 8) & 255, v & 255);
        return true;
    }

    private static double Channel(int c)
    {
        var s = c / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    public static double Luminance(string hex)
    {
        if (!TryParse(hex, out var c)) throw new FormatException($"Not a #RRGGBB colour: {hex}");
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>Contrast ratio from 1 (identical) to 21 (black on white).</summary>
    public static double Contrast(string a, string b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }
}
