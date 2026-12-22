using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Pixelsaurr.Core.Timeline;
using SkiaSharp;

namespace Pixelsaurr.Media.Library;

/// <summary>A row of small frames of one video, one every <see cref="Interval"/>, stored as a single PNG of <see cref="Count"/> equal tiles.</summary>
public sealed record Filmstrip(string Path, int Count, MediaTime Interval, int TileWidth, int TileHeight)
{
    public const int TileBoxWidth = 96;
    public const int TileBoxHeight = 40;
    public const int MaxTiles = 160;

    public static int CountFor(MediaTime duration) =>
        (int)Math.Clamp(Math.Ceiling(duration.TotalSeconds), 1, MaxTiles);

    public static MediaTime IntervalFor(MediaTime duration) =>
        duration.Ticks <= 0 ? MediaTime.FromSeconds(1) : new MediaTime((duration.Ticks + CountFor(duration) - 1) / CountFor(duration));

    /// <summary>The tile that shows <paramref name="sourceTime"/>.</summary>
    public int TileAt(MediaTime sourceTime) => (int)Math.Clamp(sourceTime.Ticks / Math.Max(1, Interval.Ticks), 0, Count - 1);
}

/// <summary>Makes (and caches under the cache folder) the <see cref="Filmstrip"/> of a video, off the UI thread.</summary>
public sealed class FilmstripBuilder(IMediaBackend backend, string cacheDirectory)
{
    private readonly string _directory = System.IO.Path.Combine(cacheDirectory, "filmstrips");

    public Task<Filmstrip?> BuildAsync(string path, MediaTime duration, CancellationToken cancellationToken = default) =>
        Task.Run(() => Build(path, duration, cancellationToken), cancellationToken);

    /// <returns>The strip, or null when the file has no decodable video.</returns>
    public Filmstrip? Build(string path, MediaTime duration, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(path);
        if (!info.Exists || duration.Ticks <= 0)
        {
            return null;
        }

        var count = Filmstrip.CountFor(duration);
        var interval = Filmstrip.IntervalFor(duration);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"v2|{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{count}")))[..32];
        var file = System.IO.Path.Combine(_directory, key + ".png");
        if (File.Exists(file) && ReadSize(file) is { } cached)
        {
            return new Filmstrip(file, count, interval, cached.Width / count, cached.Height);
        }

        try
        {
            using var decoder = backend.OpenVideo(path, new VideoDecodeOptions(Filmstrip.TileBoxWidth, Filmstrip.TileBoxHeight, Threads: 2));
            SKBitmap? strip = null;
            var tileWidth = 0;
            try
            {
                for (var i = 0; i < count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var frame = decoder.FrameAt(interval * i + new MediaTime(interval.Ticks / 2), cancellationToken);
                    if (frame is null)
                    {
                        continue;
                    }

                    if (strip is null)
                    {
                        tileWidth = frame.Width;
                        strip = new SKBitmap(new SKImageInfo(tileWidth * count, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                        strip.Erase(SKColors.Black);
                    }

                    Paste(strip, frame, i * tileWidth, tileWidth);
                }

                if (strip is null)
                {
                    return null;
                }

                Directory.CreateDirectory(_directory);
                using var image = SKImage.FromBitmap(strip);
                using var data = image.Encode(SKEncodedImageFormat.Png, 80);
                return CacheFile.TryWrite(file, data.SaveTo) ? new Filmstrip(file, count, interval, tileWidth, strip.Height) : null;
            }
            finally
            {
                strip?.Dispose();
            }
        }
        catch (MediaException)
        {
            return null;
        }
    }

    private static (int Width, int Height)? ReadSize(string file)
    {
        using var codec = SKCodec.Create(file);
        return codec is null ? null : (codec.Info.Width, codec.Info.Height);
    }

    private static void Paste(SKBitmap strip, VideoFrame frame, int x, int tileWidth)
    {
        var handle = GCHandle.Alloc(frame.Pixels, GCHandleType.Pinned);
        try
        {
            using var tile = new SKBitmap();
            tile.InstallPixels(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), handle.AddrOfPinnedObject(), frame.Stride);
            using var canvas = new SKCanvas(strip);
            canvas.DrawBitmap(tile, new SKRect(x, 0, x + tileWidth, strip.Height));
        }
        finally
        {
            handle.Free();
        }
    }
}
