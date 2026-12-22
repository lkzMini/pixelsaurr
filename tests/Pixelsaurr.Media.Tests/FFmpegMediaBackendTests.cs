using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.FFmpeg;

namespace Pixelsaurr.Media.Tests;

public class FFmpegMediaBackendTests(SampleMedia sample) : IClassFixture<SampleMedia>
{
    private static readonly FrameRate Rate30 = FrameRate.Fps30;
    private readonly IMediaBackend _backend = new FFmpegMediaBackend();

    /// <summary>Frame n of the generated clips is a flat gray of luma 20 + n (limited range); returns n, give or take one from rounding.</summary>
    internal static int FrameIndex(VideoFrame frame)
    {
        var center = (frame.Height / 2) * frame.Stride + (frame.Width / 2) * 4;
        var gray = frame.Pixels[center];
        return (int)Math.Round(gray * 219 / 255.0 + 16 - 20);
    }

    private static void AssertShowsFrame(int expected, VideoFrame? frame)
    {
        Assert.NotNull(frame);
        Assert.InRange(FrameIndex(frame), expected - 1, expected + 1);
    }

    [Fact]
    public void Probe_reports_streams_and_duration()
    {
        var info = _backend.Probe(sample.VideoPath);

        var video = Assert.Single(info.VideoStreams);
        Assert.Equal("h264", video.Codec);
        Assert.Equal(SampleMedia.Width, video.Width);
        Assert.Equal(SampleMedia.Height, video.Height);
        Assert.Equal(new FrameRate(SampleMedia.Fps, 1), video.FrameRate);
        Assert.False(video.IsVariableFrameRate);
        var audio = Assert.Single(info.AudioStreams);
        Assert.Equal("aac", audio.Codec);
        var tolerance = MediaTime.FromSeconds(0.1);
        Assert.InRange(info.Duration.Ticks, (SampleMedia.Duration - tolerance).Ticks, (SampleMedia.Duration + tolerance).Ticks);
    }

    [Fact]
    public void Probe_flags_variable_frame_rate()
    {
        var info = _backend.Probe(sample.VariableRatePath);

        Assert.True(Assert.Single(info.VideoStreams).IsVariableFrameRate);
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
        Assert.Equal(MediaTime.Zero, frames[0].Timestamp);
        Assert.All(frames, f => Assert.Equal(SampleMedia.Width * 4 * SampleMedia.Height, f.Pixels.Length));
        Assert.Equal(frames.OrderBy(f => f.Timestamp).Select(f => f.Timestamp), frames.Select(f => f.Timestamp));
    }

    [Fact]
    public void Scales_to_fit_the_box_keeping_aspect()
    {
        using var decoder = _backend.OpenVideo(sample.VideoPath, new VideoDecodeOptions(MaxWidth: 160, MaxHeight: 160));

        var frame = decoder.ReadNextFrame(TestContext.Current.CancellationToken);

        Assert.NotNull(frame);
        Assert.Equal(160, frame.Width);
        Assert.Equal(120, frame.Height);
    }

    [Fact]
    public void Long_gop_seek_lands_exactly_on_the_requested_frame_in_any_order()
    {
        using var decoder = _backend.OpenVideo(sample.LongGopPath, new VideoDecodeOptions());
        var cancellation = TestContext.Current.CancellationToken;

        // Forward jumps, backward jumps, repeats, and runs of consecutive frames (no seek needed).
        int[] order = [0, 1, 2, 170, 100, 100, 101, 102, 99, 179, 3, 150, 151, 152, 60, 59, 58, 0];
        foreach (var n in order)
        {
            var frame = decoder.FrameAt(Rate30.FrameToTime(n), cancellation);

            Assert.NotNull(frame);
            Assert.Equal(Rate30.FrameToTime(n), frame.Timestamp);
            AssertShowsFrame(n, frame);
        }
    }

    [Fact]
    public void A_time_between_frames_shows_the_frame_that_started_before_it()
    {
        using var decoder = _backend.OpenVideo(sample.LongGopPath, new VideoDecodeOptions());
        var cancellation = TestContext.Current.CancellationToken;

        foreach (var n in new[] { 45, 46, 10, 120 })
        {
            var inside = Rate30.FrameToTime(n) + new MediaTime(Rate30.FrameDuration.Ticks - 1);

            var frame = decoder.FrameAt(inside, cancellation);

            AssertShowsFrame(n, frame);
        }
    }

    [Fact]
    public void Past_the_end_shows_the_last_frame_and_before_the_start_the_first()
    {
        using var decoder = _backend.OpenVideo(sample.LongGopPath, new VideoDecodeOptions());
        var cancellation = TestContext.Current.CancellationToken;

        AssertShowsFrame(SampleMedia.LongGopFrames - 1, decoder.FrameAt(MediaTime.FromSeconds(60), cancellation));
        AssertShowsFrame(0, decoder.FrameAt(MediaTime.Zero, cancellation));
    }

    [Fact]
    public void Variable_frame_rate_seek_returns_the_frame_displayed_at_that_time()
    {
        using var decoder = _backend.OpenVideo(sample.VariableRatePath, new VideoDecodeOptions());
        var cancellation = TestContext.Current.CancellationToken;
        var times = SampleMedia.VariableRateTimes;
        var rng = new Random(7);
        var requests = Enumerable.Range(0, 60).Select(_ => MediaTime.FromRational(rng.Next(0, 4 * 30 * 10), 1, 300)).ToList();
        requests.AddRange(times.Select(t => t));

        foreach (var request in requests)
        {
            var expected = times.Select((time, index) => (time, index)).Last(p => p.time <= request || p.index == 0);

            var frame = decoder.FrameAt(request, cancellation);

            Assert.NotNull(frame);
            Assert.Equal(expected.time, frame.Timestamp);
            AssertShowsFrame(expected.index, frame);
        }
    }

    [Fact]
    public void Sequential_frame_requests_match_a_cold_seek_to_each_frame()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var sequential = _backend.OpenVideo(sample.LongGopPath, new VideoDecodeOptions());

        for (var n = 0; n < 40; n++)
        {
            using var cold = _backend.OpenVideo(sample.LongGopPath, new VideoDecodeOptions());
            var a = sequential.FrameAt(Rate30.FrameToTime(n), cancellation)!;
            var b = cold.FrameAt(Rate30.FrameToTime(n), cancellation)!;

            Assert.Equal(b.Timestamp, a.Timestamp);
            Assert.Equal(b.Pixels, a.Pixels);
        }
    }

    [Fact]
    public void Hardware_preference_falls_back_to_software_without_errors_and_decodes_the_same_frames()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var hardware = _backend.OpenVideo(sample.LongGopPath, new VideoDecodeOptions(PreferHardware: true));
        using var software = _backend.OpenVideo(sample.LongGopPath, new VideoDecodeOptions());

        foreach (var n in new[] { 0, 5, 90, 30, 179 })
        {
            var a = hardware.FrameAt(Rate30.FrameToTime(n), cancellation)!;
            var b = software.FrameAt(Rate30.FrameToTime(n), cancellation)!;

            Assert.Equal(b.Timestamp, a.Timestamp);
            AssertShowsFrame(n, a);
        }
    }

    [Fact]
    public void Cancellation_stops_a_seek()
    {
        using var decoder = _backend.OpenVideo(sample.LongGopPath, new VideoDecodeOptions());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => decoder.FrameAt(Rate30.FrameToTime(100), cancellation.Token));
    }

    [Fact]
    public void Audio_only_file_cannot_open_video()
    {
        var ex = Assert.Throws<MediaException>(() => _backend.OpenVideo(sample.AudioOnlyPath, new VideoDecodeOptions()));

        Assert.Equal(MediaError.NoVideoStream, ex.Error);
    }
}
