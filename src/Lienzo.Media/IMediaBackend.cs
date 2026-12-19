using Lienzo.Core.Timeline;

namespace Lienzo.Media;

/// <summary>
/// Decoding backend for preview. The only implementation is FFmpeg via FFmpeg.AutoGen with the libraries bundled with the app
/// (<see cref="FFmpeg.FFmpegMediaBackend"/>, docs/DECISIONS.md D-002), so nothing outside this assembly may depend on FFmpeg types.
/// Times are source-relative: 0 is the first frame of the stream.
/// </summary>
public interface IMediaBackend
{
    /// <summary>Reads container and stream information without decoding.</summary>
    /// <exception cref="MediaException">The file is missing, unreadable or not a media file, or the backend is unavailable.</exception>
    MediaInfo Probe(string path);

    /// <summary>Opens the best video stream of <paramref name="path"/> for sequential decoding and precise seeking.</summary>
    /// <exception cref="MediaException">The file has no decodable video stream, or the backend is unavailable.</exception>
    IVideoDecoder OpenVideo(string path, VideoDecodeOptions options);
}

/// <summary>A decoder is owned by one thread at a time; it is not thread-safe.</summary>
public interface IVideoDecoder : IDisposable
{
    VideoStreamInfo Stream { get; }

    /// <summary>True when frames are decoded on the GPU (VAAPI) and read back.</summary>
    bool IsHardwareAccelerated { get; }

    /// <summary>The frame after the last one returned, or null at the end of the stream.</summary>
    VideoFrame? ReadNextFrame(CancellationToken cancellationToken = default);

    /// <summary>
    /// The frame displayed at <paramref name="position"/>: the last frame whose timestamp is at or before it (the first frame if the
    /// position is before the start, the last if past the end). Seeks to the previous keyframe and decodes forward when needed,
    /// and continues sequentially when the position is just ahead of the previous request.
    /// </summary>
    VideoFrame? FrameAt(MediaTime position, CancellationToken cancellationToken = default);
}

/// <param name="MaxWidth">Output fits inside this box, keeping the aspect ratio. 0 = source size.</param>
/// <param name="PreferHardware">Try VAAPI first and fall back to software silently.</param>
public sealed record VideoDecodeOptions(int MaxWidth = 0, int MaxHeight = 0, bool PreferHardware = false);

/// <summary>A decoded frame as 32-bit BGRA (opaque), row stride = <see cref="Stride"/> bytes. <see cref="Timestamp"/> is the source time of the frame.</summary>
public sealed record VideoFrame(int Width, int Height, int Stride, byte[] Pixels, MediaTime Timestamp)
{
    public long ByteCount => Pixels.Length;
}
