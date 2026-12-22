using Pixelsaurr.Core;

namespace Pixelsaurr.Core.Tests;

public class AppPathsTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] vars) =>
        key => vars.FirstOrDefault(v => v.Key == key).Value;

    [Fact]
    public void Linux_uses_xdg_cache_home_when_set()
    {
        var paths = new AppPaths(Env(("HOME", "/home/u"), ("XDG_CACHE_HOME", "/tmp/xdgcache")), isWindows: false);
        Assert.Equal(Path.Combine("/tmp/xdgcache", "lienzo"), paths.CacheDirectory);
    }

    [Fact]
    public void Linux_falls_back_to_home_dot_cache()
    {
        var paths = new AppPaths(Env(("HOME", "/home/u")), isWindows: false);
        Assert.Equal(Path.Combine("/home/u", ".cache", "lienzo"), paths.CacheDirectory);
        Assert.Equal(Path.Combine("/home/u", ".config", "lienzo"), paths.ConfigDirectory);
    }

    [Fact]
    public void Linux_ignores_relative_xdg_value()
    {
        var paths = new AppPaths(Env(("HOME", "/home/u"), ("XDG_CACHE_HOME", "relative/path")), isWindows: false);
        Assert.Equal(Path.Combine("/home/u", ".cache", "lienzo"), paths.CacheDirectory);
    }

    [Fact]
    public void Missing_home_throws_clear_error()
    {
        var paths = new AppPaths(Env(), isWindows: false);
        var ex = Assert.Throws<InvalidOperationException>(() => paths.CacheDirectory);
        Assert.Contains("HOME", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Linux_state_uses_xdg_state_home_or_local_state()
    {
        Assert.Equal(Path.Combine("/s", "lienzo", "autosave"), new AppPaths(Env(("HOME", "/home/u"), ("XDG_STATE_HOME", "/s")), isWindows: false).AutosaveDirectory);
        Assert.Equal(Path.Combine("/home/u", ".local", "state", "lienzo", "logs"), new AppPaths(Env(("HOME", "/home/u")), isWindows: false).LogDirectory);
    }

    [Fact]
    public void Windows_uses_local_and_roaming_appdata()
    {
        var paths = new AppPaths(Env(("LOCALAPPDATA", @"C:\L"), ("APPDATA", @"C:\R")), isWindows: true);

        Assert.Equal(Path.Combine(@"C:\L", "Lienzo", "cache"), paths.CacheDirectory);
        Assert.Equal(Path.Combine(@"C:\R", "Lienzo", "settings.json"), paths.SettingsFile);
    }
}
