using System.Text.Json;
using System.Text.Json.Nodes;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Files;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.Core.Migration;

/// <summary>
/// Brings what the app kept when it was called Lienzo: settings, recent files, autosaved documents and recordings of
/// projects never saved. It only copies: the old folders are never written to or deleted.
/// Each thing is copied whole under a temporary name, renamed, and noted down. If it is cut short, the next start goes
/// on with whatever is not in the notes, so nothing is lost and nothing already discarded comes back.
/// </summary>
public sealed class LienzoData : IDisposable
{
    private const string Done = "done";
    private const string SettingsStep = "settings";
    private const string RecentKey = "recentFiles";
    private const string CacheKey = "cacheDirectory";
    private static readonly TimeSpan OtherWindow = TimeSpan.FromSeconds(10);

    private readonly AppPaths _new;
    private readonly AppPaths _old;
    private readonly HashSet<string> _copied = new(StringComparer.Ordinal);
    private readonly List<LienzoCopyFailure> _failures = [];
    private readonly FileStream? _notes;

    /// <summary>When there is something to bring, this waits for another window that is already doing it.</summary>
    /// <exception cref="IOException">The notes cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The notes cannot be written.</exception>
    public LienzoData(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _new = paths;
        _old = paths.OfLienzo();
        if (!File.Exists(_old.SettingsFile) && !Directory.Exists(_old.AutosaveDirectory) && !Directory.Exists(_old.RecordingsDirectory))
        {
            return;
        }

        Directory.CreateDirectory(paths.StateDirectory);
        _notes = OpenNotes(Path.Combine(paths.StateDirectory, "copied-from-lienzo.txt"));
        using var reader = new StreamReader(_notes, leaveOpen: true);
        while (reader.ReadLine() is { } line)
        {
            _copied.Add(line);
        }

        if (_copied.Contains(Done))
        {
            _notes.Dispose();
            _notes = null;
            return;
        }

        _notes.Seek(0, SeekOrigin.End);
        if (_notes.Position > 0)
        {
            // A line that a crash cut in half must not join the next one.
            _notes.WriteByte((byte)'\n');
        }
    }

    /// <summary>Whether something is still to be copied.</summary>
    public bool IsPending => _notes is not null && !_copied.Contains(Done);

    public IReadOnlyList<LienzoCopyFailure> Failures => _failures;

    public void Dispose() => _notes?.Dispose();

    /// <summary>Quick, and needed before the settings are read. Settings changed since an attempt that failed are kept.</summary>
    public void CopySettings()
    {
        if (!IsPending || !File.Exists(_old.SettingsFile))
        {
            return;
        }

        Try(SettingsStep, _old.SettingsFile, () =>
        {
            var content = File.ReadAllBytes(_old.SettingsFile);
            if (ReadObject(content) is { } settings)
            {
                if (File.Exists(_new.SettingsFile) && ReadObject(File.ReadAllBytes(_new.SettingsFile)) is { } current)
                {
                    KeepChanges(settings, current);
                }

                if (settings[CacheKey] is JsonValue value && value.TryGetValue<string>(out var cache))
                {
                    settings[CacheKey] = Moved(cache, _old.CacheDirectory, _new.CacheDirectory);
                }

                content = System.Text.Encoding.UTF8.GetBytes(settings.ToJsonString());
            }

            // A file that cannot be read is copied as it is: the app has its own way of telling about it.
            Directory.CreateDirectory(_new.ConfigDirectory);
            WriteWhole(_new.SettingsFile, stream => stream.Write(content), overwrite: true);
        });
    }

    /// <summary>Copies recordings and autosaved documents. Returns true once there is nothing left to bring.</summary>
    /// <exception cref="OperationCanceledException">Cancelled; the next start goes on from there.</exception>
    public bool CopyDocuments(CancellationToken cancellationToken = default)
    {
        if (!IsPending)
        {
            return true;
        }

        // Recordings first: the autosaved projects point to them.
        foreach (var file in Files(_old.RecordingsDirectory, SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(_old.RecordingsDirectory, file);
            Try("recordings/" + relative.Replace('\\', '/'), file, () => CopyFile(file, Path.Combine(_new.RecordingsDirectory, relative), cancellationToken));
        }

        foreach (var session in Directory.Exists(_old.AutosaveDirectory) ? Directory.EnumerateDirectories(_old.AutosaveDirectory) : [])
        {
            Try("autosave/" + Path.GetFileName(session), session, () => CopySession(session, cancellationToken));
        }

        if (_failures.Count > 0)
        {
            return false;
        }

        Note(Done);
        return true;
    }

    /// <summary>
    /// Where a file of the old recordings folder was copied to; any other path, or one not copied, comes back as it is.
    /// Projects are not rewritten: this is applied to the paths they hold when they are opened.
    /// </summary>
    public static string Resolve(AppPaths paths, string path)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var moved = Moved(path, paths.OfLienzo().RecordingsDirectory, paths.RecordingsDirectory);
        return File.Exists(moved) ? moved : path;
    }

    private static string Moved(string path, string from, string to)
    {
        var folder = from + Path.DirectorySeparatorChar;
        return FilePaths.AreSame(path, from) ? to
            : path.Length > folder.Length && FilePaths.AreSame(path[..folder.Length], folder) ? Path.Combine(to, path[folder.Length..])
            : path;
    }

    private static IEnumerable<string> Files(string folder, SearchOption depth) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", depth) : [];

    private static FileStream OpenNotes(string file)
    {
        var limit = DateTime.UtcNow + OtherWindow;
        while (true)
        {
            try
            {
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < limit)
            {
                Thread.Sleep(50);
            }
        }
    }

    private void Try(string step, string source, Action copy)
    {
        if (_copied.Contains(step))
        {
            return;
        }

        try
        {
            copy();
            Note(step);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _failures.Add(new LienzoCopyFailure(source, ex));
        }
    }

    private void Note(string step)
    {
        _notes!.Write(System.Text.Encoding.UTF8.GetBytes(step + "\n"));
        _notes.Flush(flushToDisk: true);
        _copied.Add(step);
    }

    private void CopySession(string session, CancellationToken cancellationToken)
    {
        if (AutosaveStore.IsSessionAlive(session))
        {
            throw new IOException("Lienzo is still open.");
        }

        var destination = Path.Combine(_new.AutosaveDirectory, Path.GetFileName(session));
        if (Directory.Exists(destination))
        {
            return;
        }

        // The whole session at once: half of one would look like an empty one, and those are deleted.
        var temporary = Path.Combine(_new.StateDirectory, "copying-from-lienzo");
        if (Directory.Exists(temporary))
        {
            Directory.Delete(temporary, recursive: true);
        }

        Directory.CreateDirectory(temporary);
        foreach (var file in Files(session, SearchOption.TopDirectoryOnly).Where(f => Path.GetFileName(f) != AutosaveStore.LockFileName))
        {
            CopyFile(file, Path.Combine(temporary, Path.GetFileName(file)), cancellationToken);
        }

        Directory.CreateDirectory(_new.AutosaveDirectory);
        Directory.Move(temporary, destination);
    }

    private static void CopyFile(string source, string destination, CancellationToken cancellationToken)
    {
        if (File.Exists(destination))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            WriteWhole(destination, output => input.CopyToAsync(output, cancellationToken).GetAwaiter().GetResult(), overwrite: false);
        }

        File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(source));
    }

    private static void WriteWhole(string destination, Action<FileStream> write, bool overwrite)
    {
        var temporary = destination + ".copying";
        using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            write(output);
            output.Flush(flushToDisk: true);
        }

        File.Move(temporary, destination, overwrite);
    }

    private static JsonObject? ReadObject(byte[] content)
    {
        try
        {
            return JsonNode.Parse(content) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Over the old settings, those that are no longer the default ones, and the recent files of both.</summary>
    private static void KeepChanges(JsonObject settings, JsonObject current)
    {
        var defaults = JsonSerializer.SerializeToNode(new AppSettings(), SettingsJsonContext.Default.AppSettings)!.AsObject();
        var recent = Strings(current[RecentKey]).Concat(Strings(settings[RecentKey])).Distinct(FilePaths.Comparer).ToList();
        foreach (var (name, value) in current)
        {
            if (!JsonNode.DeepEquals(value, defaults[name]))
            {
                settings[name] = value?.DeepClone();
            }
        }

        settings[RecentKey] = new JsonArray([.. recent.Select(r => JsonValue.Create(r))]);
    }

    private static IEnumerable<string> Strings(JsonNode? list) =>
        (list as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var text) ? text : null).OfType<string>();
}

public sealed record LienzoCopyFailure(string Path, Exception Error);
