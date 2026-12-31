using System.Text;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Export;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Speech;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.Services;

/// <summary>
/// "pixelsaurr --check": uses everything that has to travel inside the package (image codecs, the model that finds the subject, the speech library, FFmpeg, OpenAL) and says
/// what works, without a window. It tells whether a package is complete on a computer with nothing installed.
/// </summary>
internal static class SelfCheck
{
    public const string Argument = "--check";

    private const int Width = 320;
    private const int Height = 180;

    /// <summary>Returns 0 when everything works.</summary>
    public static async Task<int> RunAsync(TextWriter output)
    {
        var folder = Directory.CreateTempSubdirectory("pixelsaurr-check-").FullName;
        var failures = 0;

        async Task Check(string name, Func<Task<string>> work)
        {
            try
            {
                await output.WriteLineAsync($"ok      {name}: {await work()}");
            }
            catch (Exception ex)
            {
                failures++;
                await output.WriteLineAsync($"FAILED  {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        try
        {
            var photo = Path.Combine(folder, "photo.png");
            var sound = Path.Combine(folder, "sound.wav");
            await Check("Images", () => Task.FromResult(Images(folder, photo)));
            await Check("Subject of a photo", () => Task.FromResult(Subject()));
            await Check("Subtitles", () => Task.FromResult(WhisperSpeechToText.LoadLibrary().Trim()));
            await Check("Illustrations", () => Task.FromResult(Illustrations(folder)));
            await Check("FFmpeg libraries", () => Task.FromResult(FFmpegLibraries.EnsureLoaded().VersionString));
            await Check("ffmpeg program", async () =>
                await FFmpegExecutable.GetVersionAsync(FFmpegExecutable.Bundled) ?? throw new FileNotFoundException(FFmpegExecutable.Bundled));
            await File.WriteAllBytesAsync(sound, Tone());
            foreach (var format in Enum.GetValues<Media.Export.ExportFormat>())
            {
                await Check($"Export {format}", () => ExportAsync(folder, photo, sound, format));
            }

            await Check("OpenAL", () => AudioDevices.IsAvailable
                ? Task.FromResult($"{AudioDevices.ListOutputDevices().Devices.Count} outputs, {AudioDevices.ListInputDevices().Devices.Count} microphones")
                : throw new DllNotFoundException("OpenAL"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        await output.WriteLineAsync(failures == 0 ? "Everything works." : $"{failures} failed.");
        return failures == 0 ? 0 : 1;
    }

    private static string Images(string folder, string photo)
    {
        var pixels = new PixelBuffer(Width, Height);
        for (var i = 0; i < pixels.Pixels.Length; i += 4)
        {
            (pixels.Pixels[i], pixels.Pixels[i + 1], pixels.Pixels[i + 2], pixels.Pixels[i + 3]) = (0x40, 0x90, 0xD0, 255);
        }

        var formats = Enum.GetValues<Imaging.ExportFormat>();
        foreach (var format in formats)
        {
            var path = Path.Combine(folder, "image" + ImageFormats.Extension(format));
            ImageExporter.Export(pixels, null, path, new ExportOptions(format));
            var read = ImageImporter.Import(path).Layers[0].Pixels;
            if (Math.Abs(read.Pixels[(read.Stride * (read.Height / 2)) + 2] - 0xD0) > 12)
            {
                throw new InvalidDataException($"{format} does not come back as it was written");
            }
        }

        ImageExporter.Export(pixels, null, photo, new ExportOptions(Imaging.ExportFormat.Png));
        return string.Join(", ", formats);
    }

    /// <summary>A red ball in front of a wall, whatever memory is free.</summary>
    private static string Subject()
    {
        var picture = new PixelBuffer(Width, Height);
        using var pinned = new PinnedPixels(picture);
        using var surface = pinned.CreateSurface();
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(200, 30, 30) };
        surface.Canvas.Clear(new SKColor(200, 206, 212));
        surface.Canvas.DrawCircle(Width / 2, Height / 2, Height / 4, paint);
        surface.Flush();
        var subject = new SubjectFinder(SubjectFinder.BundledModel, () => long.MaxValue).Find(picture, null, CancellationToken.None);
        return subject[((Height / 2) * Width) + (Width / 2)] > 200 && subject[0] < 50 ? "found" : throw new InvalidDataException("It was not found.");
    }

    private static string Illustrations(string folder)
    {
        var document = VectorDocument.CreateBlank("Check", new Artboard("Check", Width, Height), "Layer");
        document.LayerAt(0).Children.Add(new VectorShape("Text", new TextGeometry("Pixelsaurr", "Inter", 40)) { Transform = Matrix2D.Translation(20, 80) });
        var formats = Enum.GetValues<VectorExportFormat>();
        foreach (var format in formats)
        {
            using var file = File.Create(Path.Combine(folder, "drawing." + format.ToString().ToLowerInvariant()));
            VectorExport.Export(document, format, new VectorExportOptions(), file);
        }

        _ = ImageImporter.Import(Path.Combine(folder, "drawing.svg"));
        return string.Join(", ", formats);
    }

    private static async Task<string> ExportAsync(string folder, string photo, string sound, Media.Export.ExportFormat format)
    {
        var second = MediaTime.FromSeconds(1);
        var document = VideoDocument.CreateBlank("Check", new VideoSettings(Width, Height, FrameRate.Fps25), "Video", "Audio");
        var picture = new MediaReference(MediaKind.Image, photo);
        var tone = new MediaReference(MediaKind.Audio, sound);
        document.Media.Add(picture);
        document.Media.Add(tone);
        document.Tracks[0].Clips = [new Clip(Guid.NewGuid(), picture.Id, MediaTime.Zero, MediaTime.Zero, second)];
        document.Tracks[1].Clips = [new Clip(Guid.NewGuid(), tone.Id, MediaTime.Zero, MediaTime.Zero, second)];

        var backend = new FFmpegMediaBackend();
        var exporter = new VideoExporter(backend, new ImagingStillLoader(), new UnfinishedExports(Path.Combine(folder, "notes")));
        var settings = new ExportSettings(format, Width, Height, FrameRate.Fps25, UseHardware: false);
        var path = Path.Combine(folder, "film" + ExportSettings.Extension(format));
        var result = await exporter.ExportAsync(
            ExportSource.From(document, AudioTimeline.From(document)), settings, FFmpegExecutable.Bundled, path, Path.Combine(folder, "temporary"));

        using var heard = backend.OpenAudio(path);
        if (heard.ReadNext() is null)
        {
            throw new InvalidDataException("the file has no sound");
        }

        return result.Encoder ?? "sound only";
    }

    /// <summary>One second of a 440 Hz tone, as a 16-bit mono WAV file.</summary>
    private static byte[] Tone()
    {
        const int Rate = AudioFormat.SampleRate;
        using var file = new MemoryStream();
        using (var writer = new BinaryWriter(file, Encoding.ASCII))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + (Rate * 2));
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(Rate);
            writer.Write(Rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(Rate * 2);
            for (var i = 0; i < Rate; i++)
            {
                writer.Write((short)(8000 * Math.Sin(2 * Math.PI * 440 * i / Rate)));
            }
        }

        return file.ToArray();
    }
}
