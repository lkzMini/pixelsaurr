namespace Pixelsaurr.Media.Export;

/// <summary>
/// Remembers which files an export is writing, so that if the app or the computer goes down halfway the next start can
/// delete them. Each export holds its note open, which tells the ones still running in another window from the dead ones.
/// </summary>
public sealed class UnfinishedExports(string directory)
{
    public const string PartExtension = ".part";
    private const string NoteExtension = ".export";

    /// <summary>Notes down files about to be written; disposing the result deletes whichever are still there, and the note.</summary>
    public IDisposable Begin(params IReadOnlyList<string> files)
    {
        Directory.CreateDirectory(directory);
        var note = Path.Combine(directory, Guid.NewGuid().ToString("N") + NoteExtension);
        var stream = new FileStream(note, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using (var writer = new StreamWriter(stream, leaveOpen: true))
        {
            foreach (var file in files)
            {
                writer.WriteLine(file);
            }
        }

        stream.Flush(flushToDisk: true);
        return new Note(stream, note, files);
    }

    /// <summary>Deletes what the exports of a run that never finished left behind.</summary>
    public void CleanUp()
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var note in Directory.EnumerateFiles(directory, "*" + NoteExtension))
        {
            try
            {
                string[] files;
                using (var stream = new FileStream(note, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                using (var reader = new StreamReader(stream))
                {
                    files = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                }

                foreach (var file in files.Where(f => f.EndsWith(PartExtension, StringComparison.Ordinal)))
                {
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                    }
                }

                File.Delete(note);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still being written by another window, or on a disk that is not there today: next time.
            }
        }
    }

    private sealed class Note(FileStream stream, string path, IReadOnlyList<string> files) : IDisposable
    {
        public void Dispose()
        {
            var left = files.Count(f => !Delete(f));
            stream.Dispose();
            if (left == 0)
            {
                Delete(path);
            }
        }

        /// <summary>Windows may keep a file busy for a moment after the process that wrote it is gone.</summary>
        private static bool Delete(string file)
        {
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    File.Delete(file);
                    return true;
                }
                catch (DirectoryNotFoundException)
                {
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
                }
            }

            return false;
        }
    }
}
