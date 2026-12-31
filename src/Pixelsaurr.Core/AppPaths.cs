namespace Pixelsaurr.Core;

/// <summary>
/// Per-user folders for cache, settings and state: XDG on Linux, %LOCALAPPDATA% / %APPDATA% on Windows.
/// </summary>
public sealed class AppPaths
{
    private readonly string _folderName;
    private readonly Func<string, string?> _getEnv;
    private readonly bool _isWindows;

    public AppPaths()
        : this(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows())
    {
    }

    public AppPaths(Func<string, string?> getEnvironmentVariable, bool isWindows)
        : this(getEnvironmentVariable, isWindows, isWindows ? "Pixelsaurr" : "pixelsaurr")
    {
    }

    private AppPaths(Func<string, string?> getEnvironmentVariable, bool isWindows, string folderName)
    {
        _folderName = folderName;
        _getEnv = getEnvironmentVariable;
        _isWindows = isWindows;
    }

    /// <summary>The same folders under the name the app had before (docs/DECISIONS.md D-050). They are only read.</summary>
    public AppPaths OfLienzo() => new(_getEnv, _isWindows, _isWindows ? "Lienzo" : "lienzo");

    public string CacheDirectory => _isWindows
        ? Path.Combine(RequireEnv("LOCALAPPDATA"), _folderName, "cache")
        : Path.Combine(XdgBase("XDG_CACHE_HOME", ".cache"), _folderName);

    public string ConfigDirectory => _isWindows
        ? Path.Combine(RequireEnv("APPDATA"), _folderName)
        : Path.Combine(XdgBase("XDG_CONFIG_HOME", ".config"), _folderName);

    /// <summary>Per-machine state that survives cache cleanup: autosave and logs.</summary>
    public string StateDirectory => _isWindows
        ? Path.Combine(RequireEnv("LOCALAPPDATA"), _folderName, "state")
        : Path.Combine(XdgBase("XDG_STATE_HOME", Path.Combine(".local", "state")), _folderName);

    /// <summary>Voice recordings of projects that were never saved. Nothing deletes them on its own.</summary>
    public string RecordingsDirectory => _isWindows
        ? Path.Combine(RequireEnv("LOCALAPPDATA"), _folderName, "recordings")
        : Path.Combine(XdgBase("XDG_DATA_HOME", Path.Combine(".local", "share")), _folderName, "recordings");

    /// <summary>Speech models that were downloaded; large, so clearing the cache leaves them.</summary>
    public string ModelsDirectory => _isWindows
        ? Path.Combine(RequireEnv("LOCALAPPDATA"), _folderName, "models")
        : Path.Combine(XdgBase("XDG_DATA_HOME", Path.Combine(".local", "share")), _folderName, "models");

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
