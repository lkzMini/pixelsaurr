namespace Lienzo.Media;

public sealed record MediaInfo(
    string Path,
    string ContainerFormat,
    TimeSpan Duration,
    IReadOnlyList<VideoStreamInfo> VideoStreams,
    IReadOnlyList<AudioStreamInfo> AudioStreams)
{
    public bool HasVideo => VideoStreams.Count > 0;
    public bool HasAudio => AudioStreams.Count > 0;
}

public sealed record VideoStreamInfo(int Index, string Codec, int Width, int Height, double FramesPerSecond, TimeSpan Duration);

public sealed record AudioStreamInfo(int Index, string Codec, int SampleRate, int Channels, TimeSpan Duration);
