using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Files;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Playback;
using SkiaSharp;

namespace Pixelsaurr.Media.Library;

/// <summary>What the media library shows about a file.</summary>
public sealed record MediaAnalysis(MediaKind Kind, MediaProperties Properties, string? ThumbnailPath);

/// <summary>
/// Reads technical data and makes a thumbnail for a file, off the UI thread, and caches both under the cache folder
/// (keyed by path, size and modification time) so reopening a project or re-importing a file is instant.
/// </summary>
public sealed class MediaAnalyzer(IMediaBackend backend, IStillImageLoader stills, string cacheDirectory)
{
    public const int ThumbnailSize = 192;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly string _directory = Path.Combine(cacheDirectory, "library");

    public Task<MediaAnalysis> AnalyzeAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() => Analyze(path, cancellationToken), cancellationToken);

    /// <exception cref="MediaException">The file is missing or is not media FFmpeg or the image reader can open.</exception>
    public MediaAnalysis Analyze(string path, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new MediaException(MediaError.FileNotFound, path);
        }

        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"v2|{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}")))[..32];
        var dataFile = Path.Combine(_directory, key + ".json");
        var thumbFile = Path.Combine(_directory, key + ".png");

        if (TryReadCache(dataFile, out var cached))
        {
            return cached with { ThumbnailPath = File.Exists(thumbFile) ? thumbFile : null };
        }

        cancellationToken.ThrowIfCancellationRequested();
        var analysis = FileTypes.Classify(path) == FileCategory.RasterImage
            ? AnalyzeImage(path)
            : AnalyzeMedia(path, cancellationToken);

        Directory.CreateDirectory(_directory);
        var thumbnail = MakeThumbnail(analysis, path, thumbFile, cancellationToken);
        CacheFile.TryWrite(dataFile, stream => JsonSerializer.Serialize(stream, analysis with { ThumbnailPath = null }, Json));
        return analysis with { ThumbnailPath = thumbnail };
    }

    private static bool TryReadCache(string dataFile, out MediaAnalysis analysis)
    {
        analysis = null!;
        try
        {
            if (File.Exists(dataFile) && JsonSerializer.Deserialize<MediaAnalysis>(File.ReadAllText(dataFile), Json) is { } read)
            {
                analysis = read;
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }

        return false;
    }

    private MediaAnalysis AnalyzeImage(string path)
    {
        var still = stills.Load(path, ThumbnailSize, ThumbnailSize);
        var video = new VideoStreamProperties(Path.GetExtension(path).TrimStart('.').ToLowerInvariant(), still.OriginalWidth, still.OriginalHeight, FrameRate.Fps30);
        return new MediaAnalysis(MediaKind.Image, new MediaProperties(MediaReference.DefaultStillDuration, "image", video, null), null);
    }

    private MediaAnalysis AnalyzeMedia(string path, CancellationToken cancellationToken)
    {
        var info = backend.Probe(path);
        if (!info.HasVideo && !info.HasAudio)
        {
            throw new MediaException(MediaError.UnsupportedFormat, path);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new MediaAnalysis(info.HasVideo ? MediaKind.Video : MediaKind.Audio, info.ToProperties(), null);
    }

    private string? MakeThumbnail(MediaAnalysis analysis, string path, string thumbFile, CancellationToken cancellationToken)
    {
        try
        {
            VideoFrame? frame;
            switch (analysis.Kind)
            {
                case MediaKind.Image:
                    frame = stills.Load(path, ThumbnailSize, ThumbnailSize).Frame;
                    break;
                case MediaKind.Video:
                    using (var decoder = backend.OpenVideo(path, new VideoDecodeOptions(ThumbnailSize, ThumbnailSize)))
                    {
                        var at = new MediaTime(analysis.Properties.Duration.Ticks / 10);
                        frame = decoder.FrameAt(at, cancellationToken);
                    }

                    break;
                default:
                    return null;
            }

            if (frame is null)
            {
                return null;
            }

            using var bitmap = new SKBitmap();
            var pixels = System.Runtime.InteropServices.GCHandle.Alloc(frame.Pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                bitmap.InstallPixels(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), pixels.AddrOfPinnedObject(), frame.Stride);
                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 90);
                if (!CacheFile.TryWrite(thumbFile, data.SaveTo))
                {
                    return null;
                }
            }
            finally
            {
                pixels.Free();
            }

            return thumbFile;
        }
        catch (MediaException)
        {
            return null;
        }
    }
}
