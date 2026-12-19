using System.Diagnostics;

namespace Lienzo.Media.FFmpeg;

/// <summary>Finds and validates the <c>ffmpeg</c> command-line tool used for export.</summary>
public static class FFmpegExecutable
{
    private static readonly string FileName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

    /// <summary>Searches PATH (and the app folder on Windows). Returns null if not found.</summary>
    public static string? Detect()
    {
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Prepend(AppContext.BaseDirectory)
            .Select(dir => Path.Combine(dir, FileName));

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>Runs <c>ffmpeg -version</c> and returns its first line, or null if it is not a working ffmpeg.</summary>
    public static async Task<string?> GetVersionAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var startInfo = new ProcessStartInfo(path, ["-hide_banner", "-version"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            var firstLine = await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return process.ExitCode == 0 && firstLine?.StartsWith("ffmpeg version", StringComparison.Ordinal) == true
                ? firstLine
                : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
