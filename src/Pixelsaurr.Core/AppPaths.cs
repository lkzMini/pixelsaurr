namespace Pixelsaurr.Core;

/// <summary>
/// Per-user folders for cache, settings and state: XDG on Linux, %LOCALAPPDATA% / %APPDATA% on Windows.
/// </summary>
public sealed class AppPaths
{
    private const string AppFolderName = "lienzo";
    private const string WindowsAppFolderName = "Lienzo";

    private readonly Func<string, string?> _getEnv;
    private readonly bool _isWindows;

    public AppPaths()
        : this(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows())
    {
    }

    public AppPaths(Func<string, string?> getEnvironmentVariable, bool isWindows)
    {
        _getEnv = getEnvironmentVariable;
        _isWindows = isWindows;
    }

    public string CacheDirectory => _isWindows
        ? Path.Combine(RequireEnv("LOCALAPPDATA"), WindowsAppFolderName, "cache")
        : Path.Combine(XdgBase("XDG_CACHE_HOME", ".cache"), AppFolderName);

    public string ConfigDirectory => _isWindows
        ? Path.Combine(RequireEnv("APPDATA"), WindowsAppFolderName)
        : Path.Combine(XdgBase("XDG_CONFIG_HOME", ".config"), AppFolderName);

    /// <summary>Per-machine state that survives cache cleanup: autosave and logs.</summary>
    public string StateDirectory => _isWindows
        ? Path.Combine(RequireEnv("LOCALAPPDATA"), WindowsAppFolderName, "state")
        : Path.Combine(XdgBase("XDG_STATE_HOME", Path.Combine(".local", "state")), AppFolderName);

    /// <summary>Voice recordings of projects that were never saved. Nothing deletes them on its own.</summary>
    public string RecordingsDirectory => _isWindows
        ? Path.Combine(RequireEnv("LOCALAPPDATA"), WindowsAppFolderName, "recordings")
        : Path.Combine(XdgBase("XDG_DATA_HOME", Path.Combine(".local", "share")), AppFolderName, "recordings");

    public string AutosaveDirectory => Path.Combine(StateDirectory, "autosave");

    /// <summary>Notes about the exports that are running, to clean up after one that a crash cut short.</summary>
    public string ExportNotesDirectory => Path.Combine(StateDirectory, "exports");

    public string LogDirectory => Path.Combine(StateDirectory, "logs");

    public string SettingsFile => Path.Combine(ConfigDirectory, "settings.json");

    private string XdgBase(string variable, string fallbackRelativeToHome)
    {
        var value = _getEnv(variable);
        return !string.IsNullOrWhiteSpace(value) && Path.IsPathRooted(value)
            ? value
            : Path.Combine(RequireEnv("HOME"), fallbackRelativeToHome);
    }

    private string RequireEnv(string variable) =>
        _getEnv(variable) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Environment variable {variable} is not set.");
}
