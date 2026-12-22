using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var result = new SettingsStore(_temp.File("config/settings.json")).Load();

        Assert.Equal("en", result.Settings.Language);
        Assert.Equal(AppTheme.Dark, result.Settings.Theme);
        Assert.Equal(100, result.Settings.UndoMaxSteps);
        Assert.Equal(1L << 30, result.Settings.UndoMaxBytes);
        Assert.Null(result.CorruptFileBackup);
    }

    [Fact]
    public void Save_and_load_round_trip()
    {
        var store = new SettingsStore(_temp.File("config/settings.json"));
        var settings = new AppSettings
        {
            Language = "es",
            Theme = AppTheme.Light,
            FfmpegPath = "/opt/ffmpeg",
            AudioInputDevice = "Mic",
            UndoMaxSteps = 50,
            UndoMaxMemoryMegabytes = 512,
            AutosaveIntervalSeconds = 120,
        };
        settings.AddRecentFile("/tmp/a.pixelsaurr");

        store.Save(settings);
        var loaded = store.Load().Settings;

        Assert.Equal(("es", AppTheme.Light, "/opt/ffmpeg", "Mic", 50, 512, 120), (loaded.Language, loaded.Theme, loaded.FfmpegPath, loaded.AudioInputDevice, loaded.UndoMaxSteps, loaded.UndoMaxMemoryMegabytes, loaded.AutosaveIntervalSeconds));
        Assert.Equal([Path.GetFullPath("/tmp/a.pixelsaurr")], loaded.RecentFiles);
    }

    [Fact]
    public void Corrupt_file_is_backed_up_and_defaults_used()
    {
        var file = _temp.File("settings.json");
        File.WriteAllText(file, "{ this is not json");

        var result = new SettingsStore(file).Load();

        Assert.Equal("en", result.Settings.Language);
        Assert.Equal(file + ".corrupt", result.CorruptFileBackup);
        Assert.True(File.Exists(file + ".corrupt"));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        var file = _temp.File("settings.json");
        File.WriteAllText(file, """{"language":"fr","undoMaxSteps":0,"undoMaxMemoryMegabytes":999999,"autosaveIntervalSeconds":3,"ffmpegPath":"  "}""");

        var settings = new SettingsStore(file).Load().Settings;

        Assert.Equal("en", settings.Language);
        Assert.Equal(1, settings.UndoMaxSteps);
        Assert.Equal(16_384, settings.UndoMaxMemoryMegabytes);
        Assert.Equal(15, settings.AutosaveIntervalSeconds);
        Assert.Null(settings.FfmpegPath);
    }

    [Fact]
    public void Recent_files_are_deduplicated_most_recent_first_and_capped()
    {
        var settings = new AppSettings();
        for (var i = 0; i < 12; i++)
        {
            settings.AddRecentFile($"/tmp/{i}.pixelsaurr");
        }

        settings.AddRecentFile("/tmp/5.pixelsaurr");

        Assert.Equal(AppSettings.MaxRecentFiles, settings.RecentFiles.Count);
        var repeated = Path.GetFullPath("/tmp/5.pixelsaurr");
        Assert.Equal(repeated, settings.RecentFiles[0]);
        Assert.Single(settings.RecentFiles, p => p == repeated);
    }

    [Fact]
    public void Clone_does_not_share_recent_list()
    {
        var settings = new AppSettings();
        var copy = settings.Clone();

        copy.AddRecentFile("/tmp/x.pixelsaurr");

        Assert.Empty(settings.RecentFiles);
    }
}
