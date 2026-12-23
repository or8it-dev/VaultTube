namespace VaultTube.Core.Services;

/// <summary>
/// A small text log of what the embedded player did and what mpv complained about
/// (player.log next to settings.json), so a problem can be diagnosed afterwards.
/// </summary>
public static class PlayerLog
{
    private const long MaxBytes = 200_000;
    private static readonly object Gate = new();
    private static bool _started;

    public static string FilePath => Path.Combine(AppPaths.ConfigDir, "player.log");

    public static void Write(string line) => Write(line, FilePath);

    internal static void Write(string line, string path)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);

                // A new run starts a fresh file when the old one has grown large.
                if (!_started)
                {
                    _started = true;
                    if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                        File.Delete(path);
                }

                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Logging must never break playback.
        }
    }
}
