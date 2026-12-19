namespace Lienzo.Core;

/// <summary>
/// Per-user folders for cache and settings: XDG on Linux, %LOCALAPPDATA% / %APPDATA% on Windows.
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
