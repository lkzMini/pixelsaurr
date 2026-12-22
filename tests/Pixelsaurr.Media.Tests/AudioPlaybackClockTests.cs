using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.Media.Tests;

public sealed class AudioPlaybackClockTests(SampleMedia sample) : IClassFixture<SampleMedia>, IDisposable
{
    private readonly FFmpegMediaBackend _backend = new();
    private readonly List<string> _logs = [];
    private readonly List<FakeAudioOutput> _outputs = [];
    private AudioPlaybackClock? _clock;
    private int _openCalls;

    public void Dispose() => _clock?.Dispose();

    private AudioPlaybackClock CreateClock(AudioTimeline timeline, Func<IAudioOutput>? factory = null)
    {
        _clock = new AudioPlaybackClock(
            _backend,
            factory ?? (() =>
            {
                _openCalls++;
                var output = new FakeAudioOutput(AudioPlaybackClock.BufferFrames, AudioPlaybackClock.BufferCount);
                _outputs.Add(output);
                return output;
            }),
            _logs.Add,
            startThread: false);
        _clock.SetTimeline(timeline);
        return _clock;
    }

    private FakeAudioOutput Output => Assert.Single(_outputs);

    private AudioTimeline Timeline(params ClipSpec[] clips)
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, FrameRate.Fps30), "V1", "A1");
        var media = new MediaReference(
            MediaKind.Audio,
            sample.AudioPatternPath,
            properties: new MediaProperties(
                At(SampleMedia.AudioPatternFrames),
                "wav",
                null,
                new AudioStreamProperties("pcm_f32le", 48000, 2)));
        document.Media.Add(media);
        document.Tracks[1].Clips =
        [
            .. clips.Select(c => new Clip(Guid.NewGuid(), media.Id, At(c.Start), At(c.SourceIn), At(c.Duration)) { Volume = c.Volume }),
        ];
        return AudioTimeline.From(document);
    }

    [Fact]
    public void Pumps_four_buffers_and_tracks_position_from_the_playing_buffer_offset()
    {
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 48000)));
        clock.Start(MediaTime.Zero, 1);
        Assert.Equal(MediaTime.Zero, clock.Position);
        Assert.Equal(0, _openCalls);

        clock.PumpOnce();

        Assert.Equal(1, _openCalls);
        Assert.True(Output.IsPlaying);
        Assert.Equal(AudioPlaybackClock.BufferCount, Output.QueuedBuffers);
        Assert.Equal(MediaTime.Zero, clock.Position);

        Output.Advance(AudioPlaybackClock.BufferFrames);
        clock.PumpOnce();
        Assert.Equal(At(AudioPlaybackClock.BufferFrames), clock.Position);

        Output.Advance(123);
        clock.PumpOnce();
        Assert.Equal(At(AudioPlaybackClock.BufferFrames + 123), clock.Position);
        Assert.Equal(AudioPlaybackClock.BufferCount, Output.QueuedBuffers);
        Assert.Equal(0, clock.Underruns);
    }

    [Fact]
    public void Double_speed_decimates_samples_and_advances_29400_ticks_per_output_frame()
    {
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 48000)));
        clock.Start(MediaTime.Zero, 2);

        clock.PumpOnce();

        Assert.True(Output.IsPlaying);
        var first = Output.Buffers[0];
        for (var i = 0; i < AudioPlaybackClock.BufferFrames; i += 37)
        {
            Assert.Equal(SampleMedia.PatternLeft(i * 2), first[i * 2], 4);
            Assert.Equal(SampleMedia.PatternRight(i * 2), first[i * 2 + 1], 4);
        }

        Output.Advance(AudioPlaybackClock.BufferFrames / 2);
        clock.PumpOnce();
        Assert.Equal((long)AudioPlaybackClock.BufferFrames / 2 * 2 * 14_700, clock.Position.Ticks);

        Output.Advance(AudioPlaybackClock.BufferFrames / 2);
        clock.PumpOnce();
        Assert.Equal((long)AudioPlaybackClock.BufferFrames * 2 * 14_700, clock.Position.Ticks);
        Assert.Equal(0, clock.Underruns);
    }

    [Fact]
    public void Samples_are_clipped_to_unit_range_before_queueing()
    {
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 48000, Volume: 12)));
        clock.Start(MediaTime.Zero, 1);

        clock.PumpOnce();

        var first = Output.Buffers[0];
        Assert.All(first, s => Assert.InRange(s, -1f, 1f));
        Assert.Equal(1f, first[999 * 2]);
        Assert.Equal(1f, first[1000 * 2 + 1]);
        Assert.Equal(0f, first[0]);
    }

    [Fact]
    public void Gaps_are_queued_as_silence_and_the_clock_keeps_advancing()
    {
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 1000)));
        clock.Start(MediaTime.Zero, 1);

        clock.PumpOnce();

        Assert.True(Output.IsPlaying);
        Assert.Equal(AudioPlaybackClock.BufferCount, Output.QueuedBuffers);
        var first = Output.Buffers[0];
        Assert.Equal(SampleMedia.PatternLeft(500), first[500 * 2], 4);
        for (var i = 1000; i < AudioPlaybackClock.BufferFrames; i++)
        {
            Assert.Equal(0f, first[i * 2]);
        }

        for (var i = 1; i < AudioPlaybackClock.BufferCount; i++)
        {
            Assert.All(Output.Buffers[i], s => Assert.Equal(0f, s));
        }

        Output.Advance(AudioPlaybackClock.BufferFrames);
        clock.PumpOnce();
        Assert.Equal(At(AudioPlaybackClock.BufferFrames), clock.Position);
        Assert.All(Output.Buffers[^1], s => Assert.Equal(0f, s));

        Output.Advance(AudioPlaybackClock.BufferFrames);
        clock.PumpOnce();
        Assert.Equal(At(AudioPlaybackClock.BufferFrames * 2L), clock.Position);
        Assert.True(Output.IsPlaying);
        Assert.Equal(0, clock.Underruns);
    }

    [Fact]
    public void An_underrun_is_counted_and_restarts_from_the_last_played_sample()
    {
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 72000)));
        clock.Start(MediaTime.Zero, 1);
        clock.PumpOnce();

        Output.Advance(AudioPlaybackClock.BufferFrames * AudioPlaybackClock.BufferCount);
        Assert.False(Output.IsPlaying);
        clock.PumpOnce();

        var played = (long)AudioPlaybackClock.BufferFrames * AudioPlaybackClock.BufferCount;
        Assert.Equal(1, clock.Underruns);
        Assert.True(Output.IsPlaying);
        Assert.Equal(AudioPlaybackClock.BufferCount, Output.QueuedBuffers);
        Assert.Equal(At(played), clock.Position);
        Assert.Contains(_logs, l => l.Contains("underrun", StringComparison.OrdinalIgnoreCase));
        var first = Output.Buffers[0];
        Assert.Equal(SampleMedia.PatternLeft((int)played), first[0], 4);
        Assert.Equal(SampleMedia.PatternRight((int)played), first[1], 4);

        Output.Advance(AudioPlaybackClock.BufferFrames);
        clock.PumpOnce();
        Assert.Equal(At(played + AudioPlaybackClock.BufferFrames), clock.Position);
        Assert.Equal(1, clock.Underruns);
    }

    [Fact]
    public void Pause_and_seek_flush_without_counting_underruns()
    {
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 72000)));
        clock.Start(MediaTime.Zero, 1);
        clock.PumpOnce();
        Output.Advance(200);
        clock.PumpOnce();
        var beforePause = clock.Position;

        clock.Pause();
        clock.PumpOnce();

        Assert.False(clock.IsRunning);
        Assert.False(Output.IsPlaying);
        Assert.Equal(0, Output.QueuedBuffers);
        Assert.Equal(beforePause, clock.Position);
        Assert.Equal(0, clock.Underruns);

        clock.Start(beforePause, 1);
        clock.PumpOnce();
        Assert.True(Output.IsPlaying);
        Assert.Equal(AudioPlaybackClock.BufferCount, Output.QueuedBuffers);

        var target = At(24000);
        clock.Seek(target);
        Assert.Equal(target, clock.Position);
        clock.PumpOnce();

        Assert.Equal(target, clock.Position);
        Assert.True(Output.IsPlaying);
        Assert.Equal(0, clock.Underruns);
        Assert.Equal(SampleMedia.PatternLeft(24000), Output.Buffers[0][0], 4);
    }

    [Fact]
    public void Speeds_other_than_1_and_2_use_the_system_clock_and_silence_audio()
    {
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 72000)));

        clock.Start(MediaTime.Zero, 4);
        clock.PumpOnce();
        Assert.Equal(0, _openCalls);
        Assert.True(clock.IsRunning);
        Assert.Equal(4, clock.Speed);
        Thread.Sleep(100);
        var after4x = clock.Position;
        Assert.InRange(after4x.TotalSeconds, 0.15, 1.2);

        clock.Start(MediaTime.FromSeconds(5), -2);
        Thread.Sleep(100);
        var afterReverse = clock.Position;
        Assert.InRange(afterReverse.TotalSeconds, 3.8, 4.95);

        clock.Pause();
        var frozen = clock.Position;
        Thread.Sleep(50);
        Assert.Equal(frozen, clock.Position);
        Assert.Equal(0, _openCalls);

        clock.Start(after4x, 1);
        clock.PumpOnce();
        Assert.Equal(1, _openCalls);
        Assert.True(Output.IsPlaying);
        Assert.InRange(clock.Position.TotalSeconds, after4x.TotalSeconds - 0.01, after4x.TotalSeconds + 0.1);
    }

    [Fact]
    public void A_project_without_audio_clips_never_opens_the_output()
    {
        var clock = CreateClock(AudioTimeline.Empty);
        clock.Start(MediaTime.Zero, 1);
        clock.PumpOnce();
        Thread.Sleep(80);

        Assert.Equal(0, _openCalls);
        Assert.True(clock.IsRunning);
        Assert.InRange(clock.Position.TotalSeconds, 0.03, 1.0);
        clock.Pause();
        Assert.False(clock.IsRunning);
        Assert.Equal(0, clock.Underruns);
    }

    [Fact]
    public void If_the_output_cannot_open_the_clock_falls_back_to_the_system_and_logs()
    {
        var calls = 0;
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 72000)), () =>
        {
            calls++;
            throw new InvalidOperationException("no device");
        });

        clock.Start(MediaTime.Zero, 1);
        clock.PumpOnce();

        Assert.Equal(1, calls);
        Assert.True(clock.IsRunning);
        Assert.Contains(_logs, l => l.Contains("no device", StringComparison.Ordinal));
        Thread.Sleep(80);
        Assert.True(clock.Position.TotalSeconds > 0.03);
        clock.Pause();
        var frozen = clock.Position;
        Thread.Sleep(40);
        Assert.Equal(frozen, clock.Position);
    }

    [Fact]
    public void An_unplugged_output_falls_back_and_the_next_start_reopens_it()
    {
        var clock = CreateClock(Timeline(new ClipSpec(0, 0, 72000)));
        clock.Start(MediaTime.Zero, 1);
        clock.PumpOnce();

        Output.IsConnected = false;
        clock.PumpOnce();

        Assert.True(Output.Disposed);
        Assert.True(clock.IsRunning);
        Thread.Sleep(60);
        Assert.True(clock.Position > MediaTime.Zero);
        clock.Pause();

        clock.Start(MediaTime.Zero, 1);
        clock.PumpOnce();
        Assert.Equal(2, _openCalls);
        Assert.True(_outputs[1].IsPlaying);
    }

    [Fact]
    public void Timeline_changes_switch_between_system_and_audio_and_reopen_the_output()
    {
        var clock = CreateClock(AudioTimeline.Empty);
        clock.Start(MediaTime.Zero, 1);
        clock.PumpOnce();
        Thread.Sleep(60);
        var before = clock.Position;
        Assert.Equal(0, _openCalls);

        var timeline = Timeline(new ClipSpec(0, 0, 72000));
        clock.SetTimeline(timeline);
        clock.PumpOnce();

        Assert.Equal(1, _openCalls);
        Assert.True(Output.IsPlaying);
        Assert.True(clock.Position >= before);

        clock.SetTimeline(AudioTimeline.Empty);
        clock.PumpOnce();
        Assert.True(Output.Disposed);
        Assert.True(clock.IsRunning);
        Thread.Sleep(60);
        Assert.True(clock.Position > before);

        clock.SetTimeline(timeline);
        clock.PumpOnce();
        Assert.Equal(2, _openCalls);
        Assert.True(_outputs[1].IsPlaying);
    }

    [Fact]
    public void A_change_of_levels_is_mixed_into_the_next_buffer_without_restarting()
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, FrameRate.Fps30), "V1", "A1");
        var media = new MediaReference(MediaKind.Audio, sample.AudioPatternPath);
        document.Media.Add(media);
        document.Tracks[1].Clips = [new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.Zero, At(48000))];
        var clock = CreateClock(AudioTimeline.From(document));
        clock.Start(MediaTime.Zero, 1);
        clock.PumpOnce();
        Output.Advance(AudioPlaybackClock.BufferFrames);

        document.Tracks[1].Volume = 0.5;
        clock.SetTimeline(AudioTimeline.From(document));
        clock.PumpOnce();

        Assert.True(Output.IsPlaying);
        Assert.Equal(At(AudioPlaybackClock.BufferFrames), clock.Position);
        var first = AudioPlaybackClock.BufferFrames * AudioPlaybackClock.BufferCount;
        Assert.Equal(SampleMedia.PatternLeft(first) * 0.5f, Output.Buffers[^1][0], 4);
        Assert.Equal(SampleMedia.PatternLeft(AudioPlaybackClock.BufferFrames), Output.Buffers[0][0], 4);

        document.Tracks[1].IsMuted = true;
        clock.SetTimeline(AudioTimeline.From(document));
        Output.Advance(AudioPlaybackClock.BufferFrames);
        clock.PumpOnce();

        Assert.All(Output.Buffers[^1], s => Assert.Equal(0f, s));
        Assert.Equal(0, clock.Underruns);
        Assert.Equal(1, _openCalls);
    }

    private static MediaTime At(long samples) => MediaTime.FromRational(samples, 1, AudioFormat.SampleRate);

    private sealed record ClipSpec(long Start, long SourceIn, long Duration, double Volume = 1);

    private sealed class FakeAudioOutput(int bufferFrames, int bufferCount) : IAudioOutput
    {
        private readonly List<float[]> _buffers = [];
        private int _processed;
        private int _offset;

        public bool IsConnected { get; set; } = true;

        public bool IsPlaying { get; private set; }

        public int SampleOffset => IsPlaying ? _offset : 0;

        public int ProcessedBuffers => _processed;

        public int QueuedBuffers => _buffers.Count;

        public IReadOnlyList<float[]> Buffers => _buffers;

        public bool Disposed { get; private set; }

        public void Queue(ReadOnlySpan<float> samples)
        {
            if (samples.Length != bufferFrames * AudioFormat.Channels)
            {
                throw new ArgumentException("Unexpected buffer size.", nameof(samples));
            }

            if (_buffers.Count - _processed >= bufferCount)
            {
                throw new InvalidOperationException("Too many queued buffers.");
            }

            _buffers.Add(samples.ToArray());
        }

        public int UnqueueProcessed()
        {
            var count = Math.Min(_processed, _buffers.Count);
            _buffers.RemoveRange(0, count);
            _processed -= count;
            if (_buffers.Count == 0)
            {
                _offset = 0;
            }

            return count;
        }

        public void Play()
        {
            IsPlaying = _buffers.Count > _processed;
        }

        public void StopAndClear()
        {
            IsPlaying = false;
            _buffers.Clear();
            _processed = 0;
            _offset = 0;
        }

        public void Advance(int frames)
        {
            if (!IsPlaying)
            {
                return;
            }

            while (frames > 0)
            {
                if (_processed >= _buffers.Count)
                {
                    IsPlaying = false;
                    _offset = 0;
                    return;
                }

                var take = Math.Min(frames, bufferFrames - _offset);
                _offset += take;
                frames -= take;
                if (_offset >= bufferFrames)
                {
                    _processed++;
                    _offset = 0;
                    if (_processed >= _buffers.Count)
                    {
                        IsPlaying = false;
                        return;
                    }
                }
            }
        }

        public void Dispose()
        {
            Disposed = true;
            StopAndClear();
        }
    }
}
