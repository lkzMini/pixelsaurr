using System.Diagnostics;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Export;
using Pixelsaurr.Media.FFmpeg;

internal static class ExportBench
{
    /// <summary>Exports the first seconds of <paramref name="path"/> the ways the export window offers and reports how much faster than real time each goes.</summary>
    public static async Task RunAsync(string path, int seconds)
    {
        var backend = new FFmpegMediaBackend();
        var properties = backend.Probe(path).ToProperties();
        var video = properties.Video!;
        var document = VideoDocument.CreateBlank("bench", new VideoSettings(video.Width, video.Height, video.FrameRate), "V1", "A1");
        var media = new MediaReference(MediaKind.Video, path, properties: properties);
        document.Media.Add(media);
        var length = MediaTime.Min(MediaTime.FromSeconds(seconds), video.FrameRate.FloorToFrame(properties.Duration));
        foreach (var track in document.Tracks.Where(t => t.Kind == TrackKind.Video || media.HasAudio))
        {
            track.Clips = [new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.Zero, length)];
        }

        var source = ExportSource.From(document, AudioTimeline.From(document));
        var folder = Directory.CreateTempSubdirectory("pixelsaurr-bench-");
        try
        {
            var exporter = new VideoExporter(backend, null, new UnfinishedExports(folder.FullName), Console.WriteLine);
            foreach (var (format, side, hardware) in new[] { (ExportFormat.Mp4, 1080, true), (ExportFormat.Mp4, 1080, false), (ExportFormat.Mp4, 720, false), (ExportFormat.WebM, 1080, false) })
            {
                var (width, height) = ExportSettings.SizeFor(video.Width, video.Height, side);
                var settings = new ExportSettings(format, width, height, video.FrameRate, UseHardware: hardware);
                var file = Path.Combine(folder.FullName, "out" + ExportSettings.Extension(format));
                var allocated = GC.GetTotalAllocatedBytes();
                var clock = Stopwatch.StartNew();
                var result = await exporter.ExportAsync(source, settings, FFmpegExecutable.Detect()!, file, folder.FullName);
                Console.WriteLine($"{result.Encoder,-12} {width}x{height}  {length.TotalSeconds / clock.Elapsed.TotalSeconds,5:0.0}x real time  {new FileInfo(file).Length / 1024.0 / 1024 / length.TotalSeconds * 60,6:0} MB/min"
                    + $"  peak {Process.GetCurrentProcess().PeakWorkingSet64 >> 20} MB  allocated {(GC.GetTotalAllocatedBytes() - allocated) >> 20} MB");
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
