using System.Diagnostics;

namespace Pixelsaurr.Media.FFmpeg;

/// <summary>Finds and validates the <c>ffmpeg</c> command-line tool used for export.</summary>
public static class FFmpegExecutable
{
    private static readonly string FileName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

    /// <summary>The LGPL one that ships with the app (docs/DECISIONS.md D-044).</summary>
    public static string Bundled { get; } = Path.Combine(AppContext.BaseDirectory, "ffmpeg", FileName);

    /// <summary>
    /// The one installed on the computer, which may compress better (libx264, VAAPI), or else the one that ships with
    /// the app. Null if there is none.
    /// </summary>
    public static string? Detect() => Candidates().FirstOrDefault(File.Exists);

    /// <summary>The first that runs: the one chosen by the user, the installed ones and the one that ships with the app.</summary>
    public static async Task<string?> FindWorkingAsync(string? chosen, CancellationToken cancellationToken = default)
    {
        foreach (var path in Candidates().Prepend(chosen).OfType<string>())
        {
            if (await GetVersionAsync(path, cancellationToken).ConfigureAwait(false) is not null)
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>How to run <paramref name="path"/>, without a window. The bundled one needs telling where its libraries are on Linux.</summary>
    internal static ProcessStartInfo StartInfo(string path, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(path, arguments) { UseShellExecute = false, CreateNoWindow = true };
        if (OperatingSystem.IsLinux() && path == Bundled)
        {
            var libraries = Path.GetDirectoryName(path)!;
            start.Environment["LD_LIBRARY_PATH"] =
                start.Environment.TryGetValue("LD_LIBRARY_PATH", out var others) && !string.IsNullOrEmpty(others) ? $"{libraries}:{others}" : libraries;
        }

        return start;
    }

    private static IEnumerable<string> Candidates() =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, FileName))
            .Append(Bundled);

    /// <summary>Runs <c>ffmpeg -version</c> and returns its first line, or null if it is not a working ffmpeg.</summary>
    public static async Task<string?> GetVersionAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var startInfo = StartInfo(path, ["-hide_banner", "-version"]);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                await Task.WhenAll(output, errors).ConfigureAwait(false);
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                var firstLine = (await output.ConfigureAwait(false)).Split('\n')[0].Trim();
                return process.ExitCode == 0 && firstLine.StartsWith("ffmpeg version", StringComparison.Ordinal) ? firstLine : null;
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
