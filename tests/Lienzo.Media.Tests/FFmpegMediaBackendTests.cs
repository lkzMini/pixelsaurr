using Lienzo.Media.FFmpeg;

namespace Lienzo.Media.Tests;

public class FFmpegMediaBackendTests(SampleMedia sample) : IClassFixture<SampleMedia>
{
    private static readonly TimeSpan FrameDuration = TimeSpan.FromSeconds(1.0 / SampleMedia.Fps);
    private readonly IMediaBackend _backend = new FFmpegMediaBackend();

    [Fact]
    public void Probe_reports_streams_and_duration()
    {
        var info = _backend.Probe(sample.VideoPath);

        var video = Assert.Single(info.VideoStreams);
        Assert.Equal("h264", video.Codec);
        Assert.Equal(SampleMedia.Width, video.Width);
        Assert.Equal(SampleMedia.Height, video.Height);
        Assert.Equal(SampleMedia.Fps, video.FramesPerSecond, precision: 3);
        var audio = Assert.Single(info.AudioStreams);
        Assert.Equal("aac", audio.Codec);
        Assert.InRange(info.Duration, SampleMedia.Duration - TimeSpan.FromMilliseconds(100), SampleMedia.Duration + TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void Probe_audio_only_file_has_no_video()
    {
        var info = _backend.Probe(sample.AudioOnlyPath);

        Assert.False(info.HasVideo);
        Assert.Equal(48000, Assert.Single(info.AudioStreams).SampleRate);
    }

    [Fact]
    public void Probe_missing_file_reports_file_not_found()
    {
        var ex = Assert.Throws<MediaException>(() => _backend.Probe("/nonexistent/clip.mp4"));

        Assert.Equal(MediaError.FileNotFound, ex.Error);
    }

    [Fact]
    public void Probe_non_media_file_reports_unsupported_format()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "this is not a video");
        try
        {
            var ex = Assert.Throws<MediaException>(() => _backend.Probe(path));
            Assert.Equal(MediaError.UnsupportedFormat, ex.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Decodes_all_frames_in_order_as_bgra()
    {
        using var decoder = _backend.OpenVideo(sample.VideoPath, new VideoDecodeOptions());

        var frames = new List<VideoFrame>();
        while (decoder.ReadNextFrame(TestContext.Current.CancellationToken) is { } frame)
        {
            frames.Add(frame);
        }

        Assert.Equal(SampleMedia.Fps * 2, frames.Count);
        Assert.Equal(TimeSpan.Zero, frames[0].Timestamp);
        Assert.All(frames, f => Assert.Equal(SampleMedia.Width * 4 * SampleMedia.Height, f.Pixels.Length));
        Assert.Equal(frames.OrderBy(f => f.Timestamp).Select(f => f.Timestamp), frames.Select(f => f.Timestamp));
    }

    [Fact]
    public void Scales_to_requested_width_keeping_aspect()
    {
        using var decoder = _backend.OpenVideo(sample.VideoPath, new VideoDecodeOptions(TargetWidth: 160));

        var frame = decoder.ReadNextFrame(TestContext.Current.CancellationToken);

        Assert.NotNull(frame);
        Assert.Equal(160, frame.Width);
        Assert.Equal(120, frame.Height);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.52)]
    [InlineData(1.96)]
    public void Seek_lands_on_the_frame_at_that_time(double seconds)
    {
        using var decoder = _backend.OpenVideo(sample.VideoPath, new VideoDecodeOptions(TargetWidth: 160));
        var target = TimeSpan.FromSeconds(seconds);

        decoder.Seek(target, TestContext.Current.CancellationToken);
        var frame = decoder.ReadNextFrame(TestContext.Current.CancellationToken);

        Assert.NotNull(frame);
        Assert.InRange(frame.Timestamp, target - FrameDuration, target + FrameDuration);
    }

    [Fact]
    public void Audio_only_file_cannot_open_video()
    {
        var ex = Assert.Throws<MediaException>(() => _backend.OpenVideo(sample.AudioOnlyPath, new VideoDecodeOptions()));

        Assert.Equal(MediaError.NoVideoStream, ex.Error);
    }
}
