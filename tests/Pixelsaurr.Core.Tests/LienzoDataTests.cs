using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Migration;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.Core.Tests;

public abstract class LienzoDataTests : IDisposable
{
    private const string Session = "20261222-101010-42-abcdef12";
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _new;
    private readonly AppPaths _old;

    protected LienzoDataTests(bool isWindows)
    {
        _new = new AppPaths(name => name switch
        {
            "HOME" => _temp.Path,
            "APPDATA" => _temp.File("Roaming"),
            "LOCALAPPDATA" => _temp.File("Local"),
            _ => null,
        }, isWindows);
        _old = _new.OfLienzo();

        Put(Old("one/voice-1.wav"), "first take");
        Put(Old("one/voice-2.wav"), "second take");
        Put(Old("two/voice-1.wav"), "other project");
        Put(Path.Combine(_old.LogDirectory, "lienzo.log"), "log");
        new SettingsStore(_old.SettingsFile).Save(new AppSettings
        {
            Language = "es",
            Theme = AppTheme.Light,
            CacheDirectory = Path.Combine(_old.CacheDirectory, "big"),
            FfmpegPath = "/usr/bin/ffmpeg",
            RecentFiles = [Path.Combine(_temp.Path, "a.lienzo"), Path.Combine(_temp.Path, "b.lienzo")],
        });
        PutSession(Session);
    }

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Old(string name) => Path.GetFullPath(Path.Combine(_old.RecordingsDirectory, name));

    private string New(string name) => Path.GetFullPath(Path.Combine(_new.RecordingsDirectory, name));

    private static void Put(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void PutSession(string name)
    {
        var folder = Path.Combine(_old.AutosaveDirectory, name);
        var id = Guid.NewGuid();
        Put(Path.Combine(folder, "session.lock"), "");
        Put(Path.Combine(folder, $"{id:N}.lienzo"), "project");
        Put(Path.Combine(folder, $"{id:N}.json"), $$"""{"documentId":"{{id}}","kind":"Video","title":"{{name}}","originalPath":null,"savedAt":"2026-12-22T10:10:10+00:00"}""");
    }

    private Dictionary<string, string> OldFiles() =>
        new[] { _old.ConfigDirectory, _old.StateDirectory, _old.RecordingsDirectory }
            .SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)).Distinct()
            .ToDictionary(f => f, f => File.ReadAllText(f) + File.GetLastWriteTimeUtc(f).Ticks);

    private bool Copy(CancellationToken cancellationToken = default)
    {
        using var data = new LienzoData(_new);
        data.CopySettings();
        return data.CopyDocuments(cancellationToken);
    }

    private AppSettings Settings() => new SettingsStore(_new.SettingsFile).Load().Settings;

    private IReadOnlyList<RecoverableDocument> Recoverable()
    {
        using var store = new AutosaveStore(_new.AutosaveDirectory);
        return store.FindRecoverable();
    }

    [Fact]
    public void Everything_is_copied_and_the_old_folders_are_left_as_they_were()
    {
        var before = OldFiles();

        Assert.True(Copy());

        Assert.Equal(before, OldFiles());
        Assert.Equal("first take", File.ReadAllText(New("one/voice-1.wav")));
        Assert.Equal("second take", File.ReadAllText(New("one/voice-2.wav")));
        Assert.Equal("other project", File.ReadAllText(New("two/voice-1.wav")));
        Assert.Equal(File.GetLastWriteTimeUtc(Old("two/voice-1.wav")), File.GetLastWriteTimeUtc(New("two/voice-1.wav")));
        Assert.Equal(Session, Assert.Single(Recoverable()).Info.Title);
        var settings = Settings();
        Assert.Equal(("es", AppTheme.Light, "/usr/bin/ffmpeg"), (settings.Language, settings.Theme, settings.FfmpegPath));
        Assert.Equal(2, settings.RecentFiles.Count);
        Assert.Equal(Path.Combine(_new.CacheDirectory, "big"), settings.CacheDirectory);
    }

    [Fact]
    public void It_happens_only_once()
    {
        Assert.True(Copy());
        File.Delete(New("one/voice-1.wav"));
        new SettingsStore(_new.SettingsFile).Save(new AppSettings());

        using (var again = new LienzoData(_new))
        {
            Assert.False(again.IsPending);
        }

        Assert.True(Copy());
        Assert.False(File.Exists(New("one/voice-1.wav")));
        Assert.Equal("en", Settings().Language);
    }

    [Fact]
    public void Without_Lienzo_nothing_is_written()
    {
        using var empty = new TempDirectory();
        using var data = new LienzoData(new AppPaths(_ => empty.Path, isWindows: false));

        Assert.False(data.IsPending);
        Assert.Empty(Directory.EnumerateFileSystemEntries(empty.Path));
    }

    [Fact]
    public void A_file_that_cannot_be_read_does_not_stop_the_rest_and_is_tried_again()
    {
        using (new FileStream(Old("one/voice-1.wav"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (var data = new LienzoData(_new))
        {
            data.CopySettings();
            Assert.False(data.CopyDocuments(TestContext.Current.CancellationToken));
            Assert.Equal(Old("one/voice-1.wav"), Assert.Single(data.Failures).Path);
        }

        Assert.False(File.Exists(New("one/voice-1.wav")));
        Assert.True(File.Exists(New("one/voice-2.wav")));

        // Meanwhile the app is used: this must survive the second attempt.
        AutosaveStore.Discard(Assert.Single(Recoverable()));
        File.Delete(New("two/voice-1.wav"));
        var settings = Settings();
        settings.Language = "en";
        new SettingsStore(_new.SettingsFile).Save(settings);

        Assert.True(Copy());
        Assert.Equal("first take", File.ReadAllText(New("one/voice-1.wav")));
        Assert.Empty(Recoverable());
        Assert.False(File.Exists(New("two/voice-1.wav")));
        Assert.Equal("en", Settings().Language);
    }

    [Fact]
    public void Cut_short_halfway_it_goes_on_the_next_time()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Copy(cancelled.Token));

        // What a power cut leaves: half a file, half a session, half a line in the notes and a copy not noted down.
        Put(New("one/voice-1.wav.copying"), "fir");
        Put(Path.Combine(_new.StateDirectory, "copying-from-lienzo", "half.lienzo"), "pro");
        Put(New("one/voice-2.wav"), "second take");
        File.AppendAllText(Path.Combine(_new.StateDirectory, "copied-from-lienzo.txt"), "recordings/tw");

        Assert.True(Copy());

        Assert.Equal("first take", File.ReadAllText(New("one/voice-1.wav")));
        Assert.Equal("other project", File.ReadAllText(New("two/voice-1.wav")));
        Assert.Equal(3, Directory.GetFiles(_new.RecordingsDirectory, "*", SearchOption.AllDirectories).Length);
        Assert.False(Directory.Exists(Path.Combine(_new.StateDirectory, "copying-from-lienzo")));
        Assert.Equal(Session, Assert.Single(Recoverable()).Info.Title);
    }

    [Fact]
    public void Settings_that_could_not_be_copied_join_the_ones_made_since()
    {
        using (new FileStream(_old.SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(Copy());
        }

        new SettingsStore(_new.SettingsFile).Save(new AppSettings { UndoMaxSteps = 7, RecentFiles = [Path.Combine(_temp.Path, "new.pixelsaurr")] });

        Assert.True(Copy());

        var settings = Settings();
        Assert.Equal(("es", AppTheme.Light, 7), (settings.Language, settings.Theme, settings.UndoMaxSteps));
        Assert.Equal(["new.pixelsaurr", "a.lienzo", "b.lienzo"], settings.RecentFiles.Select(Path.GetFileName));
    }

    [Fact]
    public void Settings_that_cannot_be_understood_are_copied_and_left_in_place()
    {
        File.WriteAllText(_old.SettingsFile, "{ broken");

        Assert.True(Copy());

        Assert.Equal("{ broken", File.ReadAllText(_old.SettingsFile));
        Assert.NotNull(new SettingsStore(_new.SettingsFile).Load().CorruptFileBackup);
    }

    [Fact]
    public void A_session_still_open_waits_until_it_is_closed()
    {
        const string Live = "20261222-111111-43-abcdef12";
        PutSession(Live);
        using (new FileStream(Path.Combine(_old.AutosaveDirectory, Live, "session.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(Copy());
        }

        Assert.Equal([Session], Recoverable().Select(r => r.Info.Title));

        Assert.True(Copy());
        Assert.Equal(2, Recoverable().Count);
    }

    [Fact]
    public void Paths_to_old_recordings_lead_to_the_copies()
    {
        Assert.Equal(Old("one/voice-1.wav"), LienzoData.Resolve(_new, Old("one/voice-1.wav")));

        Assert.True(Copy());

        Assert.Equal(New("one/voice-1.wav"), LienzoData.Resolve(_new, Old("one/voice-1.wav")));
        Assert.Equal(Old("one/gone.wav"), LienzoData.Resolve(_new, Old("one/gone.wav")));
        Assert.Equal("/music/a.wav", LienzoData.Resolve(_new, "/music/a.wav"));
        Assert.Equal(_old.RecordingsDirectory + "-other/a.wav", LienzoData.Resolve(_new, _old.RecordingsDirectory + "-other/a.wav"));
    }
}

public sealed class LienzoDataOnWindowsTests() : LienzoDataTests(isWindows: true);

public sealed class LienzoDataOnLinuxTests() : LienzoDataTests(isWindows: false);
