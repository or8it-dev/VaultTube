using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.Services;

/// <summary>
/// Applies an <see cref="AppTheme"/> while the app is running. The VaultTube brushes in App.axaml are changed in
/// place, so everything that uses them (including controls that are already on screen) updates at once, and the
/// Fluent palette is set for the standard controls (scrollbars, pop-ups, text boxes).
/// </summary>
public static class ThemeService
{
    public static void Apply(AppTheme theme)
    {
        var app = Application.Current;
        if (app is null) return;

        SetBrush(app, "VtBlueBrush", theme.Blue);
        SetBrush(app, "VtHighlightBrush", theme.Highlight);
        SetBrush(app, "VtGrey1Brush", theme.Grey1);
        SetBrush(app, "VtGrey2Brush", theme.Grey2);
        SetBrush(app, "VtGrey3Brush", theme.Grey3);
        SetBrush(app, "VtDeepBrush", theme.Deep);
        SetBrush(app, "VtTextBrush", theme.Text);
        SetBrush(app, "VtTextSoftBrush", theme.TextSoft);
        SetBrush(app, "VtTextDimBrush", theme.TextDim);
        SetBrush(app, "VtOverlayBrush", theme.Overlay, 0xD9);

        if (app.Resources.TryGetResource("VtWindowBrush", null, out var window) &&
            window is LinearGradientBrush gradient && gradient.GradientStops.Count >= 2)
        {
            gradient.GradientStops[0].Color = Color.Parse(theme.WindowTop);
            gradient.GradientStops[1].Color = Color.Parse(theme.WindowBottom);
        }

        var variant = theme.IsLight ? ThemeVariant.Light : ThemeVariant.Dark;
        var palette = FindFluent(app)?.Palettes.TryGetValue(variant, out var p) == true ? p : null;
        if (palette is not null)
        {
            palette.Accent = Color.Parse(theme.Highlight);
            palette.RegionColor = Color.Parse(theme.Grey3);
            palette.ChromeLow = Color.Parse(theme.Grey3);
            palette.ChromeMediumLow = Color.Parse(theme.Grey2);
            palette.ChromeMedium = Color.Parse(theme.Grey2);
            palette.ChromeHigh = Color.Parse(theme.Grey1);
            palette.ListLow = Color.Parse(theme.Grey2);
            palette.ListMedium = Color.Parse(theme.Grey1);
            palette.BaseHigh = Color.Parse(theme.Text);
            palette.BaseMediumHigh = Color.Parse(theme.TextSoft);
            palette.BaseMedium = Color.Parse(theme.TextDim);
        }

        // Moving between two dark (or two light) themes keeps the same variant, so nudge it once to make the
        // standard controls pick up the new palette in the same frame.
        if (app.RequestedThemeVariant == variant)
        {
            app.RequestedThemeVariant = theme.IsLight ? ThemeVariant.Dark : ThemeVariant.Light;
        }
        app.RequestedThemeVariant = variant;
    }

    private static FluentTheme? FindFluent(Application app) => app.Styles.OfType<FluentTheme>().FirstOrDefault();

    private static void SetBrush(Application app, string key, string hex, byte alpha = 0xFF)
    {
        if (!app.Resources.TryGetResource(key, null, out var value) || value is not SolidColorBrush brush) return;
        var c = Color.Parse(hex);
        brush.Color = Color.FromArgb(alpha, c.R, c.G, c.B);
    }
}
