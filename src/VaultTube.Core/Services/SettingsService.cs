using System.Text.Json;
using System.Text.Json.Serialization;
using VaultTube.Core.Models;

namespace VaultTube.Core.Services;

/// <summary>
/// Stores <see cref="AppSettings"/> as JSON in the user's config folder
/// (~/.config/VaultTube on Linux, %APPDATA%\VaultTube on Windows).
/// Phase 1 uses a plain file; this moves to SQLite later.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;

    public SettingsService(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "VaultTube",
            "settings.json");
    }

    public string FilePath => _path;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path)) return new AppSettings();
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception)
        {
            // A corrupt settings file should never stop the app from starting.
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch (Exception)
        {
            // Best effort: losing a setting is better than crashing.
        }
    }
}
