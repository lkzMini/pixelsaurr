using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media;

public sealed record MediaInfo(
    string Path,
    string ContainerFormat,
    MediaTime Duration,
    IReadOnlyList<VideoStreamInfo> VideoStreams,
    IReadOnlyList<AudioStreamInfo> AudioStreams)
{
    public bool HasVideo => VideoStreams.Count > 0;

    public bool HasAudio => AudioStreams.Count > 0;

    public MediaProperties ToProperties() => new(
        Duration,
        ContainerFormat,
        VideoStreams.Count > 0 ? new VideoStreamProperties(VideoStreams[0].Codec, VideoStreams[0].Width, VideoStreams[0].Height, VideoStreams[0].FrameRate) : null,
        AudioStreams.Count > 0 ? new AudioStreamProperties(AudioStreams[0].Codec, AudioStreams[0].SampleRate, AudioStreams[0].Channels) : null);
}

/// <param name="FrameRate">Average rate of the stream; the true rate varies when <paramref name="IsVariableFrameRate"/>.</param>
public sealed record VideoStreamInfo(int Index, string Codec, int Width, int Height, FrameRate FrameRate, MediaTime Duration, bool IsVariableFrameRate);

public sealed record AudioStreamInfo(int Index, string Codec, int SampleRate, int Channels, MediaTime Duration);
