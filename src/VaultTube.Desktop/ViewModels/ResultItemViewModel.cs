using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using VaultTube.Core.Models;
using VaultTube.Core.Services;
using VaultTube.Desktop.Services;

namespace VaultTube.Desktop.ViewModels;

/// <summary>One row in the search results or the subscriptions feed.</summary>
public partial class ResultItemViewModel : ObservableObject
{
    public SearchResult Result { get; }
    public string Title => Result.Title;
    public string Subtitle { get; }

    // Pieces for the big YouTube-style card
    public string Channel => Result.Channel ?? "";
    public string ChannelInitial => Channel.Length > 0 ? Channel.Trim().Substring(0, 1).ToUpperInvariant() : "?";
    public string DurationText { get; }
    public bool HasDuration => DurationText.Length > 0;
    public string CardMeta { get; }

    /// <summary>The channel's avatar circle color (the same channel always gets the same one).</summary>
    public IBrush AvatarBrush { get; }

    /// <summary>Uploaded within the last two days (feed items only).</summary>
    public bool IsNew { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ThumbOpacity))] private Bitmap? _thumbnail;

    /// <summary>0 until the picture has loaded, then 1; the card fades it in.</summary>
    public double ThumbOpacity => Thumbnail is null ? 0 : 1;

    public ResultItemViewModel(SearchResult result)
    {
        Result = result;
        AvatarBrush = new SolidColorBrush(Color.Parse(AvatarPalette.For(result.Channel)));
        IsNew = result.PublishedUtc is { } published && DateTimeOffset.UtcNow - published < TimeSpan.FromHours(48);
        DurationText = DisplayFormat.Duration(result.DurationSeconds);
        CardMeta = DisplayFormat.Join(
            DisplayFormat.Views(result.ViewCount),
            DisplayFormat.RelativeTime(result.PublishedUtc, DateTimeOffset.UtcNow));
        Subtitle = DisplayFormat.Join(
            result.Channel,
            DisplayFormat.Duration(result.DurationSeconds),
            DisplayFormat.Views(result.ViewCount),
            DisplayFormat.RelativeTime(result.PublishedUtc, DateTimeOffset.UtcNow));
    }

    public async Task LoadThumbnailAsync()
    {
        Thumbnail = await ThumbnailLoader.LoadAsync(Result.ThumbnailUrl);
    }
}
