using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;
using Lienzo.Media.FFmpeg;
using Lienzo.Media.Library;
using Lienzo.Media.Playback;

namespace Lienzo.Media.Tests;

public class FrameCacheTests
{
    private static VideoFrame Frame(int bytes) => new(1, 1, 4, new byte[bytes], MediaTime.Zero);

    [Fact]
    public void Evicts_the_least_recently_used_frames_to_stay_under_the_limit()
    {
        var cache = new FrameCache(1000);
        for (var i = 0; i < 5; i++)
        {
            cache.Add(new FrameKey("a", i, 1, 1), Frame(300));
        }

        Assert.True(cache.Bytes <= 1000);
        Assert.Equal(3, cache.Count);
        Assert.False(cache.TryGet(new FrameKey("a", 0, 1, 1), out _));
        Assert.True(cache.TryGet(new FrameKey("a", 4, 1, 1), out _));

        cache.TryGet(new FrameKey("a", 2, 1, 1), out _);
        cache.Add(new FrameKey("a", 9, 1, 1), Frame(300));
        Assert.True(cache.TryGet(new FrameKey("a", 2, 1, 1), out _));
        Assert.False(cache.TryGet(new FrameKey("a", 3, 1, 1), out _));
    }

    [Fact]
    public void Ignores_a_frame_larger_than_the_whole_cache()
    {
        var cache = new FrameCache(100);

        cache.Add(new FrameKey("a", 0, 1, 1), Frame(500));

        Assert.Equal(0, cache.Count);
    }
}

public class SystemPlaybackClockTests
{
    [Fact]
    public void Runs_from_its_start_and_freezes_when_stopped()
    {
        var clock = new SystemPlaybackClock();
        clock.Start(new MediaTime(MediaTime.TicksPerSecond), 1);
        Thread.Sleep(200);
        clock.Pause();
        var stopped = clock.Position;
        Thread.Sleep(100);

        Assert.InRange(stopped.TotalSeconds, 1.15, 1.6);
        Assert.Equal(stopped, clock.Position);
        Assert.False(clock.IsRunning);
    }

    [Fact]
    public void Speed_scales_and_can_run_backwards()
    {
        var clock = new SystemPlaybackClock();
        clock.Start(MediaTime.FromSeconds(10), -2);
        Thread.Sleep(200);

        Assert.InRange(clock.Position.TotalSeconds, 9.2, 9.7);
        clock.Seek(MediaTime.FromSeconds(3));
        Assert.InRange(clock.Position.TotalSeconds, 2.9, 3.0);
    }
}

public sealed class PreviewPlayerTests(SampleMedia sample) : IClassFixture<SampleMedia>, IDisposable
{
    private static readonly FrameRate Rate = FrameRate.Fps30;
    private readonly List<PreviewFrame> _frames = [];
    private readonly Lock _gate = new();
    private PreviewPlayer? _player;

    public void Dispose() => _player?.Dispose();

    private PreviewPlayer Start(PreviewTimeline timeline, IPlaybackClock? clock = null, IStillImageLoader? stills = null)
    {
        _player = new PreviewPlayer(new FFmpegMediaBackend(), stills, clock);
        _player.FrameReady += (_, frame) =>
        {
            lock (_gate)
            {
                _frames.Add(frame);
            }
        };
        _player.SetTimeline(timeline);
        return _player;
    }

    private static PreviewTimeline OneClip(string path, int frames, MediaKind kind = MediaKind.Video, int sourceInFrames = 0) =>
        new(320, 240, Rate,
            [[new PreviewClip(Guid.NewGuid(), MediaTime.Zero, Rate.FrameToTime(sourceInFrames), Rate.FrameToTime(frames), path, kind)]],
            Rate.FrameToTime(frames));

    private PreviewFrame WaitFor(Func<PreviewFrame, bool> predicate, int milliseconds = 5000)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < deadline)
        {
            lock (_gate)
            {
                if (_frames.LastOrDefault(predicate) is { } found)
                {
                    return found;
                }
            }

            Thread.Sleep(5);
        }

        throw new TimeoutException("no matching frame");
    }

    [Fact]
    public void Seek_shows_the_exact_frame_of_the_clip_with_its_source_offset()
    {
        var player = Start(OneClip(sample.LongGopPath, 100, sourceInFrames: 40));

        player.Seek(Rate.FrameToTime(25));

        var frame = WaitFor(f => f.Time == Rate.FrameToTime(25));
        Assert.NotNull(frame.Frame);
        Assert.Equal(Rate.FrameToTime(65), frame.Frame.Timestamp);
        Assert.Equal((320, 240), (frame.ProjectWidth, frame.ProjectHeight));
    }

    [Fact]
    public void Rapid_scrubbing_ends_on_the_last_requested_frame()
    {
        var player = Start(OneClip(sample.LongGopPath, SampleMedia.LongGopFrames));
        var rng = new Random(3);

        for (var i = 0; i < 80; i++)
        {
            player.Seek(Rate.FrameToTime(rng.Next(0, SampleMedia.LongGopFrames)));
        }

        player.Seek(Rate.FrameToTime(150));
        var last = WaitFor(f => f.Time == Rate.FrameToTime(150));

        Assert.Equal(Rate.FrameToTime(150), last.Frame!.Timestamp);
        Thread.Sleep(100);
        lock (_gate)
        {
            Assert.Equal(Rate.FrameToTime(150), _frames[^1].Time);
            Assert.True(_frames.Count < 81, "stale requests were not cancelled");
        }
    }

    [Fact]
    public void A_gap_shows_black_and_a_missing_file_reports_the_problem()
    {
        var timeline = new PreviewTimeline(320, 240, Rate,
            [[new PreviewClip(Guid.NewGuid(), Rate.FrameToTime(30), MediaTime.Zero, Rate.FrameToTime(30), "/no/such.mp4", MediaKind.Video)]],
            Rate.FrameToTime(60));
        var player = Start(timeline);

        player.Seek(Rate.FrameToTime(10));
        var black = WaitFor(f => f.Time == Rate.FrameToTime(10));
        player.Seek(Rate.FrameToTime(40));
        var missing = WaitFor(f => f.Time == Rate.FrameToTime(40));

        Assert.Null(black.Frame);
        Assert.Null(black.Problem);
        Assert.Null(missing.Frame);
        Assert.Equal(MediaError.FileNotFound, missing.Problem);
        Assert.Equal("/no/such.mp4", missing.ProblemFile);
    }

    [Fact]
    public void An_unexpected_failure_reports_the_problem_and_the_viewer_goes_on()
    {
        var bad = new PreviewClip(Guid.NewGuid(), MediaTime.Zero, MediaTime.Zero, Rate.FrameToTime(10), "/bad.png", MediaKind.Image);
        var good = bad with { ClipId = Guid.NewGuid(), Start = Rate.FrameToTime(10), Path = "/good.png" };
        var still = new VideoFrame(2, 2, 8, new byte[16], MediaTime.Zero);
        var loader = new FakeStills(path => path == "/bad.png" ? throw new ArgumentException("broken") : still);
        var player = Start(new PreviewTimeline(320, 240, Rate, [[bad, good]], Rate.FrameToTime(20)), stills: loader);

        player.Seek(Rate.FrameToTime(2));
        Assert.Equal(MediaError.DecodeFailed, WaitFor(f => f.Time == Rate.FrameToTime(2)).Problem);
        player.Seek(Rate.FrameToTime(12));
        Assert.Same(still, WaitFor(f => f.Time == Rate.FrameToTime(12)).Frame);
    }

    [Fact]
    public void The_topmost_track_wins_and_stills_come_from_the_loader()
    {
        var still = new VideoFrame(2, 2, 8, new byte[16], MediaTime.Zero);
        var loader = new FakeStills(still);
        var bottom = new PreviewClip(Guid.NewGuid(), MediaTime.Zero, MediaTime.Zero, Rate.FrameToTime(60), sample.LongGopPath, MediaKind.Video);
        var top = new PreviewClip(Guid.NewGuid(), Rate.FrameToTime(10), MediaTime.Zero, Rate.FrameToTime(10), "/photo.jpg", MediaKind.Image);
        var player = Start(new PreviewTimeline(320, 240, Rate, [[bottom], [top]], Rate.FrameToTime(60)), stills: loader);

        player.Seek(Rate.FrameToTime(15));
        var over = WaitFor(f => f.Time == Rate.FrameToTime(15));
        player.Seek(Rate.FrameToTime(25));
        var under = WaitFor(f => f.Time == Rate.FrameToTime(25));

        Assert.Same(still, over.Frame);
        Assert.Equal(Rate.FrameToTime(25), under.Frame!.Timestamp);
    }

    [Fact]
    public void Transitions_mix_the_two_clips_and_fade_to_the_colour()
    {
        var black = new VideoFrame(4, 4, 16, Solid(0), MediaTime.Zero);
        var white = new VideoFrame(4, 4, 16, Solid(255), MediaTime.Zero);
        var loader = new FakeStills(path => path == "/a.png" ? black : white);
        var a = new PreviewClip(Guid.NewGuid(), MediaTime.Zero, MediaTime.Zero, Rate.FrameToTime(30), "/a.png", MediaKind.Image);
        var b = new PreviewClip(Guid.NewGuid(), Rate.FrameToTime(30), MediaTime.Zero, Rate.FrameToTime(30), "/b.png", MediaKind.Image);
        var timeline = new PreviewTimeline(4, 4, Rate, [[a, b]], Rate.FrameToTime(60))
        {
            Transitions =
            [
                new PreviewTransition(TransitionKind.CrossDissolve, Rate.FrameToTime(25), Rate.FrameToTime(30), Rate.FrameToTime(35), a, b),
                new PreviewTransition(TransitionKind.FadeWhite, Rate.FrameToTime(50), Rate.FrameToTime(60), Rate.FrameToTime(60), b, null),
            ],
        };
        var player = Start(timeline, stills: loader);

        byte At(int frame)
        {
            player.Seek(Rate.FrameToTime(frame));
            return WaitFor(f => f.Time == Rate.FrameToTime(frame)).Frame!.Pixels[0];
        }

        Assert.Equal(0, At(20));
        var early = At(26);
        var late = At(33);
        Assert.InRange(early, 20, 90);
        Assert.InRange(late, 180, 240);
        Assert.Equal(255, At(40));
        Assert.Equal(255, At(59));
    }

    private static byte[] Solid(byte value)
    {
        var pixels = Enumerable.Repeat(value, 64).ToArray();
        for (var i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
        }

        return pixels;
    }

    [Fact]
    public void A_dissolve_between_two_parts_of_one_file_reads_both()
    {
        var a = new PreviewClip(Guid.NewGuid(), MediaTime.Zero, MediaTime.Zero, Rate.FrameToTime(30), sample.LongGopPath, MediaKind.Video);
        var b = new PreviewClip(Guid.NewGuid(), Rate.FrameToTime(30), Rate.FrameToTime(90), Rate.FrameToTime(30), sample.LongGopPath, MediaKind.Video);
        var timeline = new PreviewTimeline(320, 240, Rate, [[a, b]], Rate.FrameToTime(60))
        {
            Transitions = [new PreviewTransition(TransitionKind.CrossDissolve, Rate.FrameToTime(20), Rate.FrameToTime(30), Rate.FrameToTime(40), a, b)],
        };
        var player = Start(timeline);

        for (var frame = 18; frame < 44; frame++)
        {
            player.Seek(Rate.FrameToTime(frame));
            var shown = WaitFor(f => f.Time == Rate.FrameToTime(frame));
            Assert.Null(shown.Problem);
            Assert.NotNull(shown.Frame);
        }
    }

    [Fact]
    public void Playing_shows_every_frame_in_order_without_drops_and_stops_at_the_end()
    {
        var player = Start(OneClip(sample.LongGopPath, 45));
        var ended = new ManualResetEventSlim();
        player.PlaybackEnded += (_, _) => ended.Set();
        player.Seek(MediaTime.Zero);
        WaitFor(f => f.Time == MediaTime.Zero);
        player.ResetStats();

        player.Play();

        Assert.True(ended.Wait(5000), "playback did not reach the end");
        var stats = player.Stats;
        Assert.False(player.IsPlaying);
        Assert.InRange(stats.FramesShown, 40, 46);
        Assert.True(stats.FramesDropped <= 3, $"dropped {stats.FramesDropped}");
        lock (_gate)
        {
            var times = _frames.Skip(1).Select(f => f.Time).ToList();
            Assert.Equal(times.OrderBy(t => t), times);
        }
    }

    [Fact]
    public void Pausing_freezes_the_playhead_and_seeking_while_playing_jumps()
    {
        var player = Start(OneClip(sample.LongGopPath, SampleMedia.LongGopFrames));
        player.Play();
        Thread.Sleep(300);
        player.Seek(Rate.FrameToTime(120));
        Thread.Sleep(150);
        player.Pause();
        var paused = player.Position;
        Thread.Sleep(150);

        Assert.InRange(paused.Ticks, Rate.FrameToTime(120).Ticks, Rate.FrameToTime(150).Ticks);
        Assert.Equal(paused, player.Position);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public void Changing_the_resolution_re_renders_at_the_new_size()
    {
        var player = Start(OneClip(sample.LongGopPath, 60));
        player.Seek(Rate.FrameToTime(5));
        Assert.Equal(320, WaitFor(f => f.Time == Rate.FrameToTime(5)).Frame!.Width);

        player.SetResolution(2, preferHardware: false);

        var half = WaitFor(f => f.Frame is { Width: 160 });
        Assert.Equal(120, half.Frame!.Height);
    }

    private sealed class FakeStills(Func<string, VideoFrame> frameOf) : IStillImageLoader
    {
        public FakeStills(VideoFrame frame)
            : this(_ => frame)
        {
        }

        public StillImage Load(string path, int maxWidth, int maxHeight) => new(frameOf(path), 4000, 3000);
    }
}

public sealed class MediaAnalyzerTests(SampleMedia sample) : IClassFixture<SampleMedia>, IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "lienzo-cache-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }
    }

    [Fact]
    public async Task Video_is_analyzed_with_a_cached_thumbnail_and_properties()
    {
        var analyzer = new MediaAnalyzer(new FFmpegMediaBackend(), new NoStills(), _cache);

        var first = await analyzer.AnalyzeAsync(sample.VideoPath, TestContext.Current.CancellationToken);
        var thumbnail = Assert.IsType<string>(first.ThumbnailPath);
        var written = File.GetLastWriteTimeUtc(thumbnail);
        var second = await analyzer.AnalyzeAsync(sample.VideoPath, TestContext.Current.CancellationToken);

        Assert.Equal(MediaKind.Video, first.Kind);
        Assert.Equal((320, 240), (first.Properties.Video!.Width, first.Properties.Video.Height));
        Assert.Equal("aac", first.Properties.Audio!.Codec);
        Assert.StartsWith(_cache, thumbnail, StringComparison.Ordinal);
        Assert.Equal(first.Properties, second.Properties);
        Assert.Equal(thumbnail, second.ThumbnailPath);
        Assert.Equal(written, File.GetLastWriteTimeUtc(thumbnail));
        Assert.Equal(0x89, File.ReadAllBytes(thumbnail)[0]);
    }

    [Fact]
    public async Task Audio_has_properties_but_no_thumbnail_and_a_missing_file_fails_clearly()
    {
        var analyzer = new MediaAnalyzer(new FFmpegMediaBackend(), new NoStills(), _cache);

        var audio = await analyzer.AnalyzeAsync(sample.AudioOnlyPath, TestContext.Current.CancellationToken);
        var failure = await Assert.ThrowsAsync<MediaException>(() => analyzer.AnalyzeAsync("/no/file.mp4", TestContext.Current.CancellationToken));

        Assert.Equal(MediaKind.Audio, audio.Kind);
        Assert.Null(audio.ThumbnailPath);
        Assert.Null(audio.Properties.Video);
        Assert.Equal(MediaError.FileNotFound, failure.Error);
    }

    [Fact]
    public async Task Stills_use_the_image_loader_for_size_and_thumbnail()
    {
        var photo = Path.Combine(_cache, "photo.jpg");
        Directory.CreateDirectory(_cache);
        await File.WriteAllTextAsync(photo, "x", TestContext.Current.CancellationToken);
        var analyzer = new MediaAnalyzer(new FFmpegMediaBackend(), new FixedStills(), _cache);

        var result = await analyzer.AnalyzeAsync(photo, TestContext.Current.CancellationToken);

        Assert.Equal(MediaKind.Image, result.Kind);
        Assert.Equal((4000, 3000), (result.Properties.Video!.Width, result.Properties.Video.Height));
        Assert.NotNull(result.ThumbnailPath);
    }

    private sealed class NoStills : IStillImageLoader
    {
        public StillImage Load(string path, int maxWidth, int maxHeight) => throw new NotSupportedException();
    }

    private sealed class FixedStills : IStillImageLoader
    {
        public StillImage Load(string path, int maxWidth, int maxHeight) =>
            new(new VideoFrame(4, 3, 16, new byte[48], MediaTime.Zero), 4000, 3000);
    }
}
