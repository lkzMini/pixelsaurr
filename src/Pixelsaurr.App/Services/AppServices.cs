using System.Reflection;
using Pixelsaurr.Core;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Projects;
using Pixelsaurr.Core.Settings;
using Pixelsaurr.Media.Export;

namespace Pixelsaurr.App.Services;

/// <summary>Long-lived services shared by the shell. Created once at startup; nothing here loads Magick, FFmpeg or OpenAL.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices(AppPaths paths, IRasterCodec rasterCodec, AudioDevicePlatform? audio = null)
    {
        Paths = paths;
        SettingsStore = new SettingsStore(paths.SettingsFile);
        var loaded = SettingsStore.Load();
        Settings = loaded.Settings;
        CorruptSettingsBackup = loaded.CorruptFileBackup;
        Serializer = new ProjectSerializer(rasterCodec, AppVersion);
        Autosave = new AutosaveStore(paths.AutosaveDirectory);
        UnfinishedExports = new UnfinishedExports(paths.ExportNotesDirectory);
        Media = new MediaServices(() => CacheDirectory, () => Settings.AudioOutputDevice, audio, () => Paths.ModelsDirectory);
    }

    public static string AppVersion { get; } =
        typeof(AppServices).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public AppPaths Paths { get; }

    public SettingsStore SettingsStore { get; }

    public AppSettings Settings { get; private set; }

    public string? CorruptSettingsBackup { get; }

    public ProjectSerializer Serializer { get; }

    public AutosaveStore Autosave { get; }

    public MediaServices Media { get; }

    public UnfinishedExports UnfinishedExports { get; }

    public VideoExporter CreateExporter() => new(Media.Backend, Media.Stills, UnfinishedExports, Log.Info);

    public string CacheDirectory => Settings.CacheDirectory ?? Paths.CacheDirectory;

    /// <summary>Where embedded recordings of an open project are extracted.</summary>
    public string EmbeddedMediaDirectory(Guid documentId) => Path.Combine(CacheDirectory, "projects", documentId.ToString("N"));

    /// <summary>Where the takes of a project that was never saved are recorded.</summary>
    public string RecordingsDirectory(Guid documentId) => Path.Combine(Paths.RecordingsDirectory, documentId.ToString("N"));

    public event EventHandler? SettingsChanged;

    public void UpdateSettings(AppSettings settings)
    {
        settings.Normalize();
        Settings = settings;
        SaveSettings();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SaveSettings()
    {
        try
        {
            SettingsStore.Save(Settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving settings", ex);
        }
    }

    public void Dispose() => Autosave.Dispose();
}
