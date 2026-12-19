namespace Lienzo.Media;

/// <summary>
/// Decoding backend for preview. The only implementation today is FFmpeg via FFmpeg.AutoGen
/// (<see cref="FFmpeg.FFmpegMediaBackend"/>); how FFmpeg is shipped per platform is still open (docs/DECISIONS.md D-002),
/// so nothing outside this assembly may depend on FFmpeg types.
/// </summary>
public interface IMediaBackend
{
    /// <summary>Reads container and stream information without decoding.</summary>
    /// <exception cref="MediaException">The file is missing, unreadable or not a media file, or the backend is unavailable.</exception>
    MediaInfo Probe(string path);

    /// <summary>Opens the best video stream of <paramref name="path"/> for sequential decoding and seeking.</summary>
    /// <exception cref="MediaException">The file has no decodable video stream, or the backend is unavailable.</exception>
    IVideoDecoder OpenVideo(string path, VideoDecodeOptions options);
}

public interface IVideoDecoder : IDisposable
{
    VideoStreamInfo Stream { get; }

    /// <summary>Returns the next frame in presentation order, or null at the end of the stream.</summary>
    VideoFrame? ReadNextFrame(CancellationToken cancellationToken = default);

    /// <summary>
    /// Positions the decoder so that the next <see cref="ReadNextFrame"/> returns the frame displayed at <paramref name="position"/>.
    /// </summary>
    void Seek(TimeSpan position, CancellationToken cancellationToken = default);
}

/// <param name="TargetWidth">Output width in pixels, or 0 to keep the source width.</param>
/// <param name="TargetHeight">Output height in pixels, or 0 to keep the source height (aspect is preserved when only one is set).</param>
public sealed record VideoDecodeOptions(int TargetWidth = 0, int TargetHeight = 0);

/// <summary>A decoded frame as 32-bit BGRA (opaque), row stride = <see cref="Stride"/> bytes.</summary>
public sealed record VideoFrame(int Width, int Height, int Stride, byte[] Pixels, TimeSpan Timestamp);
