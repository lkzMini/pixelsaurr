using System.Text.Json;

namespace Pixelsaurr.Core.Settings;

public sealed record SettingsLoadResult(AppSettings Settings, string? CorruptFileBackup);

public sealed class SettingsStore(string settingsFile)
{
    /// <summary>
    /// Loads settings, or defaults when the file does not exist. A corrupt file is moved aside
    /// (its new path is returned in <see cref="SettingsLoadResult.CorruptFileBackup"/>) and defaults are used.
    /// </summary>
    public SettingsLoadResult Load()
    {
        if (!File.Exists(settingsFile))
        {
            return new SettingsLoadResult(new AppSettings(), null);
        }

        try
        {
            var settings = JsonSerializer.Deserialize(File.ReadAllBytes(settingsFile), SettingsJsonContext.Default.AppSettings)
                ?? new AppSettings();
            settings.Normalize();
            return new SettingsLoadResult(settings, null);
        }
        catch (JsonException)
        {
            var backup = settingsFile + ".corrupt";
            File.Move(settingsFile, backup, overwrite: true);
            return new SettingsLoadResult(new AppSettings(), backup);
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
        var temporary = settingsFile + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJsonContext.Default.AppSettings));
        File.Move(temporary, settingsFile, overwrite: true);
    }
}
