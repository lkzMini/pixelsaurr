using System.Diagnostics;
using Lienzo.Media.FFmpeg;

namespace Lienzo.Media.Tests;

/// <summary>Generates a short test clip once per test run with the ffmpeg CLI.</summary>
public sealed class SampleMedia : IDisposable
{
    public const int Width = 320;
    public const int Height = 240;
    public const int Fps = 25;
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(2);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lienzo-tests-" + Guid.NewGuid().ToString("N"));

    public SampleMedia()
    {
        Directory.CreateDirectory(_directory);
        VideoPath = Path.Combine(_directory, "clip.mp4");
        AudioOnlyPath = Path.Combine(_directory, "tone.wav");
        Run($"-f lavfi -i testsrc=size={Width}x{Height}:rate={Fps}:duration=2 -f lavfi -i sine=frequency=440:duration=2 "
            + $"-c:v libx264 -pix_fmt yuv420p -g 10 -c:a aac -shortest \"{VideoPath}\"");
        Run($"-f lavfi -i sine=frequency=440:duration=1 -ar 48000 \"{AudioOnlyPath}\"");
    }

    public string VideoPath { get; }

    public string AudioOnlyPath { get; }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static void Run(string arguments)
    {
        var ffmpeg = FFmpegExecutable.Detect() ?? throw new InvalidOperationException("ffmpeg not found in PATH");
        using var process = Process.Start(new ProcessStartInfo(ffmpeg, "-hide_banner -loglevel error -y " + arguments)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("ffmpeg failed: " + errors);
        }
    }
}
