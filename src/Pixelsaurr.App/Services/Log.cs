namespace Pixelsaurr.App.Services;

/// <summary>Minimal append-only log in the state folder; rotates once at 1 MB.</summary>
public static class Log
{
    private const long MaxBytes = 1 << 20;
    private static readonly Lock WriteLock = new();
    private static string? _file;

    public static string? FilePath => _file;

    public static void Initialize(string directory)
    {
        Directory.CreateDirectory(directory);
        _file = Path.Combine(directory, "pixelsaurr.log");
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string context, Exception exception) => Write("ERROR", $"{context}: {exception}");

    private static void Write(string level, string message)
    {
        if (_file is null)
        {
            return;
        }

        lock (WriteLock)
        {
            try
            {
                if (File.Exists(_file) && new FileInfo(_file).Length > MaxBytes)
                {
                    File.Move(_file, _file + ".1", overwrite: true);
                }

                File.AppendAllText(_file, $"{DateTimeOffset.Now:O} {level} {message}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Logging must never take the app down.
            }
        }
    }
}
