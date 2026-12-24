using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VaultTube.Core.Services;

/// <summary>One stretch of a video that the SponsorBlock community marked as skippable.</summary>
public sealed record SponsorSegment(double Start, double End, string Category);

/// <summary>
/// Looks up skippable segments (sponsors, self-promotion, interaction reminders) from sponsor.ajay.app.
/// Uses the privacy-preserving endpoint: only the first 4 characters of the video id's SHA-256 are sent.
/// </summary>
public sealed partial class SponsorBlockService
{
    public static readonly IReadOnlyList<string> DefaultCategories = ["sponsor", "selfpromo", "interaction"];

    /// <summary>The categories the settings page offers.</summary>
    public static readonly IReadOnlyList<string> AllCategories = ["sponsor", "selfpromo", "interaction", "intro", "outro", "preview", "filler"];

    /// <summary>Keeps only known categories (no duplicates, in the standard order). An empty or unusable list becomes the defaults.</summary>
    public static IReadOnlyList<string> CleanCategories(IEnumerable<string>? chosen)
    {
        var set = new HashSet<string>(chosen ?? [], StringComparer.Ordinal);
        var clean = AllCategories.Where(set.Contains).ToList();
        return clean.Count == 0 ? DefaultCategories : clean;
    }

    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public SponsorBlockService(HttpClient http, string baseUrl = "https://sponsor.ajay.app")
    {
        _http = http;
        _baseUrl = baseUrl.TrimEnd('/');
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoIdPattern();

    [GeneratedRegex("^[a-z_]{1,32}$")]
    private static partial Regex CategoryPattern();

    /// <summary>The first 4 hex characters of the SHA-256 of the video id (what is sent to the server).</summary>
    public static string HashPrefix(string videoId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(videoId))).ToLowerInvariant()[..4];

    public async Task<IReadOnlyList<SponsorSegment>> GetSegmentsAsync(
        string videoId, IEnumerable<string>? categories = null, CancellationToken ct = default)
    {
        if (!VideoIdPattern().IsMatch(videoId)) return [];

        var wanted = (categories ?? DefaultCategories).Where(c => CategoryPattern().IsMatch(c)).Distinct().ToList();
        if (wanted.Count == 0) return [];

        var categoryJson = JsonSerializer.Serialize(wanted);
        var url = $"{_baseUrl}/api/skipSegments/{HashPrefix(videoId)}" +
                  $"?categories={Uri.EscapeDataString(categoryJson)}&actionTypes={Uri.EscapeDataString("[\"skip\"]")}";

        using var response = await _http.GetAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return []; // nothing submitted for this prefix
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct);
        return Parse(json, videoId, wanted);
    }

    /// <summary>Picks this video's segments out of the server's reply for the hash prefix.</summary>
    public static IReadOnlyList<SponsorSegment> Parse(string json, string videoId, IReadOnlyCollection<string> wanted)
    {
        var result = new List<SponsorSegment>();
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return result;

        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (!entry.TryGetProperty("videoID", out var id) || id.GetString() != videoId) continue;
            if (!entry.TryGetProperty("segments", out var segments) || segments.ValueKind != JsonValueKind.Array) continue;

            foreach (var item in segments.EnumerateArray())
            {
                if (result.Count >= 200) break;

                var category = item.TryGetProperty("category", out var c) ? c.GetString() : null;
                if (category is null || !wanted.Contains(category)) continue;

                if (item.TryGetProperty("actionType", out var action) && action.GetString() is { } a && a != "skip") continue;

                if (!item.TryGetProperty("segment", out var span) || span.ValueKind != JsonValueKind.Array || span.GetArrayLength() != 2)
                    continue;

                var start = span[0].ValueKind == JsonValueKind.Number ? span[0].GetDouble() : double.NaN;
                var end = span[1].ValueKind == JsonValueKind.Number ? span[1].GetDouble() : double.NaN;
                if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start) continue;

                result.Add(new SponsorSegment(start, end, category));
            }
        }

        return result.OrderBy(s => s.Start).ToList();
    }

    /// <summary>Where to jump if the playback position is inside a segment, or null when it isn't.</summary>
    public static SponsorSegment? SegmentAt(IReadOnlyList<SponsorSegment> segments, double position)
    {
        foreach (var segment in segments)
            if (position >= segment.Start - 0.05 && position < segment.End - 0.3)
                return segment;
        return null;
    }
}
