namespace VaultTube.Core.Models;

/// <summary>A named stretch of a video, from the uploader's chapter list.</summary>
public sealed record VideoChapter(double StartSeconds, double EndSeconds, string Title)
{
    /// <summary>The chapter playing at a position, or null when the position is outside every chapter.</summary>
    public static VideoChapter? At(IReadOnlyList<VideoChapter> chapters, double positionSeconds)
    {
        foreach (var chapter in chapters)
            if (positionSeconds >= chapter.StartSeconds && positionSeconds < chapter.EndSeconds)
                return chapter;
        return null;
    }
}
