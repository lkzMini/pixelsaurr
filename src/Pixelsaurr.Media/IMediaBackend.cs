using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media;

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

    /// <summary>Opens the best audio stream of <paramref name="path"/> for sequential decoding and precise seeking.</summary>
    /// <exception cref="MediaException">The file has no decodable audio stream, or the backend is unavailable.</exception>
    IAudioDecoder OpenAudio(string path);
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
/// <param name="Threads">Threads the decoder may use; 0 = as many as there are.</param>
public sealed record VideoDecodeOptions(int MaxWidth = 0, int MaxHeight = 0, bool PreferHardware = false, int Threads = 0)
{
    /// <summary>Scales smaller pictures up to fill the box, with a finer (and slower) method than the preview's.</summary>
    public bool Enlarge { get; init; }
}

/// <summary>A decoded frame as 32-bit BGRA (opaque), row stride = <see cref="Stride"/> bytes. <see cref="Timestamp"/> is the source time of the frame.</summary>
public sealed record VideoFrame(int Width, int Height, int Stride, byte[] Pixels, MediaTime Timestamp)
{
    public long ByteCount => Pixels.Length;
}

/// <summary>
/// Decodes the best audio stream of a file as interleaved 32-bit float PCM at 48 kHz stereo, which is the project's mix
/// format. One thread at a time; it is not thread-safe.
/// </summary>
public interface IAudioDecoder : IDisposable
{
    AudioStreamInfo Stream { get; }

    int SampleRate { get; }

    int Channels { get; }

    /// <summary>The block after the last one returned, or null at the end of the stream.</summary>
    AudioBlock? ReadNext(CancellationToken cancellationToken = default);

    /// <summary>
    /// The block that starts at the sample containing <paramref name="position"/> (the first sample if the position is before
    /// the start; null at or past the end). Seeks to the previous packet and decodes forward when needed, and continues
    /// sequentially when the position is just ahead of the previous request, so consecutive calls cover the stream exactly.
    /// </summary>
    AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default);
}

/// <summary>PCM samples interleaved by channel. <see cref="Timestamp"/> is the source time of the first sample.</summary>
public sealed record AudioBlock(MediaTime Timestamp, int SampleRate, int Channels, float[] Samples)
{
    public int FrameCount => Samples.Length / Channels;

    public MediaTime Duration => MediaTime.FromRational(FrameCount, 1, SampleRate);
}
