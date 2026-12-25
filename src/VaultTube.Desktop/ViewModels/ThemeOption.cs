using Avalonia.Media;
using VaultTube.Core.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>A theme as shown in Settings > Appearance: its name and a little preview made of its own colours.</summary>
public sealed class ThemeOption
{
    public ThemeOption(AppTheme theme)
    {
        Theme = theme;
        PageBrush = Make(theme.Grey3);
        CardBrush = Make(theme.Grey2);
        BorderBrush = Make(theme.Grey1);
        BlueBrush = Make(theme.Blue);
        HighlightBrush = Make(theme.Highlight);
        TextBrush = Make(theme.Text);
        Kind = theme.IsLight ? "Light" : "Dark";
    }

    public AppTheme Theme { get; }
    public string Id => Theme.Id;
    public string Name => Theme.Name;
    public string Kind { get; }
    public IBrush PageBrush { get; }
    public IBrush CardBrush { get; }
    public IBrush BorderBrush { get; }
    public IBrush BlueBrush { get; }
    public IBrush HighlightBrush { get; }
    public IBrush TextBrush { get; }

    private static IBrush Make(string hex) => new SolidColorBrush(Color.Parse(hex));
}
