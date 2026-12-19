using System.Diagnostics;
using Lienzo.Core.Timeline;
using Lienzo.Media.FFmpeg;

namespace Lienzo.Media.Tests;

/// <summary>Generates a short test clip once per test run with the ffmpeg CLI.</summary>
public sealed class SampleMedia : IDisposable
{
    public const int Width = 320;
    public const int Height = 240;
    public const int Fps = 25;
    public static readonly MediaTime Duration = new(2 * MediaTime.TicksPerSecond);

    /// <summary>Frames in <see cref="LongGopPath"/> (30 fps, one keyframe at the start).</summary>
    public const int LongGopFrames = 180;

    /// <summary>Presentation times of the frames in <see cref="VariableRatePath"/> (10 fps for 2 s, then 30 fps for 2 s), in seconds as rationals of 1/30.</summary>
    public static readonly IReadOnlyList<MediaTime> VariableRateTimes =
    [
        .. Enumerable.Range(0, 20).Select(n => MediaTime.FromRational(n * 3, 1, 30)),
        .. Enumerable.Range(0, 60).Select(n => MediaTime.FromRational(60 + n, 1, 30)),
    ];

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lienzo-tests-" + Guid.NewGuid().ToString("N"));

    public SampleMedia()
    {
        Directory.CreateDirectory(_directory);
        VideoPath = Path.Combine(_directory, "clip.mp4");
        AudioOnlyPath = Path.Combine(_directory, "tone.wav");
        Run($"-f lavfi -i testsrc=size={Width}x{Height}:rate={Fps}:duration=2 -f lavfi -i sine=frequency=440:duration=2 "
            + $"-c:v libx264 -pix_fmt yuv420p -g 10 -c:a aac -shortest \"{VideoPath}\"");
        Run($"-f lavfi -i sine=frequency=440:duration=1 -ar 48000 \"{AudioOnlyPath}\"");

        // Frame n is a flat gray of luma 20 + n, so a decoded frame says which frame it is.
        LongGopPath = Path.Combine(_directory, "longgop.mp4");
        Run($"-f lavfi -i color=c=gray:size=320x240:rate=30:duration=6 -vf \"geq=lum='20+N':cb=128:cr=128\" "
            + $"-c:v libx264 -pix_fmt yuv420p -g 1000 -keyint_min 1000 -sc_threshold 0 -bf 2 -crf 12 \"{LongGopPath}\"");
        VariableRatePath = Path.Combine(_directory, "vfr.mp4");
        Run($"-f lavfi -i color=c=gray:size=320x240:rate=30:duration=3 -vf \"geq=lum='20+N':cb=128:cr=128,setpts='if(lt(N,20),N*3,60+N-20)/30/TB'\" "
            + $"-fps_mode passthrough -frames:v 80 -c:v libx264 -pix_fmt yuv420p -g 1000 -keyint_min 1000 -sc_threshold 0 -bf 0 -crf 12 \"{VariableRatePath}\"");
    }

    public string VideoPath { get; }

    public string AudioOnlyPath { get; }

    public string LongGopPath { get; }

    public string VariableRatePath { get; }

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
