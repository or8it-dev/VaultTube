using System.Collections.Concurrent;
using Avalonia.Media.Imaging;

namespace VaultTube.Desktop.Services;

/// <summary>Downloads thumbnails over HTTPS and keeps decoded bitmaps in memory.</summary>
internal static class ThumbnailLoader
{
    private const int MaxCachedImages = 300;
    private const int MaxImageBytes = 5_000_000;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly ConcurrentDictionary<string, Task<Bitmap?>> Cache = new();

    public static Task<Bitmap?> LoadAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps)
        {
            return Task.FromResult<Bitmap?>(null);
        }

        if (Cache.Count > MaxCachedImages)
            Cache.Clear();

        return Cache.GetOrAdd(url, _ => FetchAsync(uri));
    }

    private static async Task<Bitmap?> FetchAsync(Uri uri)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(uri);
            if (bytes.Length == 0 || bytes.Length > MaxImageBytes) return null;

            using var stream = new MemoryStream(bytes);
            return new Bitmap(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
