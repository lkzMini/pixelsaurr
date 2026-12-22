using System.Diagnostics;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Playback;

internal static class PlaybackBench
{
    /// <summary>Plays <paramref name="path"/> in real time at full, 1/2 and 1/4 resolution and reports dropped frames and CPU use.</summary>
    public static void Run(string path, int seconds)
    {
        var backend = new FFmpegMediaBackend();
        var info = backend.Probe(path);
        var video = info.VideoStreams[0];
        var rate = video.FrameRate;
        var duration = info.Duration;
        Console.WriteLine($"{path}: {video.Width}x{video.Height} {video.Codec} {rate.Value:0.###} fps, {duration.TotalSeconds:0.#} s");
        Console.WriteLine("Divisor  Shown  Dropped  Dropped%  Avg decode ms  Worst ms  CPU (% of one core)");
        foreach (var hardware in new[] { false })
        {
            foreach (var divisor in new[] { 1, 2, 4 })
            {
                var timeline = new PreviewTimeline(video.Width, video.Height, rate,
                    [[new PreviewClip(Guid.NewGuid(), MediaTime.Zero, MediaTime.Zero, duration, path, MediaKind.Video)]], duration);
                using var player = new PreviewPlayer(backend, null);
                player.SetResolution(divisor, hardware);
                player.SetTimeline(timeline);
                player.Seek(MediaTime.Zero);
                Thread.Sleep(500);
                player.ResetStats();
                var cpu = Process.GetCurrentProcess().TotalProcessorTime;
                var clock = Stopwatch.StartNew();
                player.Play(1);
                Thread.Sleep(TimeSpan.FromSeconds(Math.Min(seconds, duration.TotalSeconds - 1)));
                player.Pause();
                var wall = clock.Elapsed;
                var used = Process.GetCurrentProcess().TotalProcessorTime - cpu;
                var stats = player.Stats;
                var total = stats.FramesShown + stats.FramesDropped;
                Console.WriteLine($"1/{divisor,-6} {stats.FramesShown,5}  {stats.FramesDropped,7}  {(total == 0 ? 0 : 100.0 * stats.FramesDropped / total),7:0.0}%  {stats.AverageDecodeMilliseconds,13:0.0}  {stats.WorstDecodeMilliseconds,8:0}  {100 * used.TotalSeconds / wall.TotalSeconds,6:0}");
            }
        }
    }
}
