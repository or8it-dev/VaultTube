namespace VaultTube.Core.Services;

/// <summary>Picks a stable accent color for a channel, so its avatar circle always looks the same.</summary>
public static class AvatarPalette
{
    // Dark enough for white text, varied enough to tell channels apart.
    public static readonly IReadOnlyList<string> Colors =
    [
        "#2E5799", "#1F9E8F", "#C98A12", "#C8405A",
        "#7B5BE0", "#2F9E5E", "#D0643A", "#2B8FD0"
    ];

    public static string For(string? channel)
    {
        var name = (channel ?? "").Trim().ToLowerInvariant();
        if (name.Length == 0) return Colors[0];

        // FNV-1a: tiny, stable across runs and machines (string.GetHashCode is not).
        uint hash = 2166136261;
        foreach (var ch in name)
        {
            hash ^= ch;
            hash *= 16777619;
        }

        return Colors[(int)(hash % (uint)Colors.Count)];
    }
}
