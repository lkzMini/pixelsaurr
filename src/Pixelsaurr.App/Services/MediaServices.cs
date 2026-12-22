using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Imaging;
using Pixelsaurr.Media;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Library;
using Pixelsaurr.Media.Playback;
using Pixelsaurr.Media.Recording;
using SkiaSharp;

namespace Pixelsaurr.App.Services;

/// <summary>Video and audio services of the app. Creating them loads nothing: FFmpeg is loaded on first use.</summary>
public sealed class MediaServices(Func<string> cacheDirectory, Func<string?>? audioOutputDevice = null, AudioDevicePlatform? devices = null)
{
    private readonly Func<string?> _audioOutputDevice = audioOutputDevice ?? (() => null);
    private readonly AudioDevicePlatform _devices = devices ?? AudioDevicePlatform.Default;

    /// <summary>Thumbnails and waveforms of the timeline.</summary>
    public WorkLane Drawings { get; } = new(2);

    /// <summary>Listening to whole files for "Improve voice": apart, because until it ends the effect is not heard.</summary>
    public WorkLane Measurements { get; } = new(1);

    /// <summary>Waveforms redrawn through the effects while the controls are moved.</summary>
    public WorkLane ImprovedDrawings { get; } = new(2);

    public IMediaBackend Backend { get; } = new FFmpegMediaBackend();

    public IStillImageLoader Stills { get; } = new ImagingStillLoader();

    public MediaAnalyzer CreateAnalyzer() => new(Backend, Stills, cacheDirectory());

    public FilmstripBuilder CreateFilmstripBuilder() => new(Backend, cacheDirectory());

    public WaveformBuilder CreateWaveformBuilder() => new(Backend, cacheDirectory());

    public AudioPlaybackClock CreateAudioClock() => new(Backend, () => _devices.OpenOutput(_audioOutputDevice()), Log.Info);

    public IReadOnlyList<string> ListInputDevices() => _devices.ListInputs();

    /// <exception cref="RecordingException">There is no usable microphone.</exception>
    public VoiceRecorder OpenRecorder(string? device) => VoiceRecorder.Open(() => _devices.OpenInput(device), Log.Info);

    public PreviewPlayer CreatePlayer(IPlaybackClock? clock = null) => new(Backend, Stills, clock, log: Log.Info);
}

/// <summary>Reads still images with the imaging module (Skia, then Magick) and scales them for the preview.</summary>
internal sealed class ImagingStillLoader : IStillImageLoader
{
    public StillImage Load(string path, int maxWidth, int maxHeight)
    {
        ImportResult imported;
        try
        {
            imported = ImageImporter.Import(path);
        }
        catch (ImageException ex)
        {
            throw new MediaException(MediaError.UnsupportedFormat, $"{path}: {ex.Message}", ex);
        }

        using var flat = Flatten(imported);
        var scale = Math.Min(1.0, Math.Min(maxWidth / (double)flat.Width, maxHeight / (double)flat.Height));
        var width = Math.Max(2, (int)Math.Round(flat.Width * scale / 2) * 2);
        var height = Math.Max(2, (int)Math.Round(flat.Height * scale / 2) * 2);
        using var scaled = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(scaled))
        {
            canvas.Clear(SKColors.Black);
            using var image = SKImage.FromBitmap(flat);
            canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        var frame = new VideoFrame(width, height, width * 4, scaled.Bytes, MediaTime.Zero);
        return new StillImage(frame, imported.Width, imported.Height);
    }

    private static SKBitmap Flatten(ImportResult imported)
    {
        var layers = imported.Layers.Select(l => new LayerState(l.Pixels, l.IsVisible, l.Opacity, l.BlendMode)).ToList();
        var buffer = layers.Count == 1 && layers[0].IsVisible && layers[0].Opacity >= 1
            ? layers[0].Pixels
            : Compositor.Flatten(layers, imported.Width, imported.Height);
        var bitmap = new SKBitmap(new SKImageInfo(buffer.Width, buffer.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        System.Runtime.InteropServices.Marshal.Copy(buffer.Pixels, 0, bitmap.GetPixels(), buffer.Pixels.Length);
        return bitmap;
    }
}
