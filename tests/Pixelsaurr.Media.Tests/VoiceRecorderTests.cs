using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Playback;
using Pixelsaurr.Media.Recording;

namespace Pixelsaurr.Media.Tests;

/// <summary>The recorder against a fake microphone whose sample n has the value n % 30000, and a hand-driven clock.</summary>
public sealed class VoiceRecorderTests : IDisposable
{
    private static readonly FrameRate Rate = FrameRate.Fps25;
    private const int FrameSamples = 1920;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pixelsaurr-record-" + Guid.NewGuid().ToString("N"));
    private readonly FakeAudioInput _input = new();

    public VoiceRecorderTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private VoiceRecorder Recorder(Func<string, Stream>? createFile = null) => new(_input, createFile, startThread: false);

    private void Capture(VoiceRecorder recorder, int frames)
    {
        _input.Capture(frames);
        recorder.Pump();
    }

    private static MediaTime At(long samples) => MediaTime.FromRational(samples, 1, AudioFormat.SampleRate);

    private static short[] Samples(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.Equal("RIFF"u8.ToArray(), bytes[..4]);
        var data = BitConverter.ToInt32(bytes, 40);
        Assert.Equal(data + 36, BitConverter.ToInt32(bytes, 4));
        Assert.True(data <= bytes.Length - 44);
        var samples = new short[data / 2];
        Buffer.BlockCopy(bytes, 44, samples, 0, data);
        return samples;
    }

    [Fact]
    public void Audio_is_aligned_with_the_position_the_clock_reports()
    {
        using var recorder = Recorder();
        var clock = new FakeClock();
        Capture(recorder, 4000);
        clock.Start(At(48000));
        recorder.Begin(_folder, "take", At(48000), clock, TimeSpan.Zero);

        Capture(recorder, 1000);
        clock.Now = At(48000 + 500);
        Capture(recorder, 1000);
        Capture(recorder, 4 * FrameSamples);

        var result = recorder.Stop(Rate);

        Assert.Equal(RecordingError.None, result.Error);
        Assert.Equal(At(48000), result.Start);
        Assert.Equal(Path.Combine(_folder, "take 001.wav"), result.Path);
        var samples = Samples(result.Path!);
        Assert.Equal(6000 - 500, samples[0]);
        Assert.Equal(6000 - 500 + 1, samples[1]);
        Assert.Equal(0, samples.Length % FrameSamples);
        Assert.Equal(At(samples.Length), result.Duration);
        Assert.False(File.Exists(result.Path + VoiceRecorder.PartSuffix));
    }

    [Theory]
    [InlineData(20, 960)]
    [InlineData(-20, -960)]
    public void Latency_compensation_moves_the_audio(int milliseconds, int shift)
    {
        using var recorder = Recorder();
        Capture(recorder, 3000);
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.FromMilliseconds(milliseconds));
        Capture(recorder, 2 * FrameSamples);

        var samples = Samples(recorder.Stop(Rate).Path!);

        Assert.Equal(3000 + shift, samples[0]);
    }

    [Fact]
    public void A_compensation_reaching_before_the_capture_is_filled_with_silence()
    {
        using var recorder = Recorder();
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.FromMilliseconds(-10));
        Capture(recorder, FrameSamples);

        var samples = Samples(recorder.Stop(Rate).Path!);

        Assert.All(samples[..480], s => Assert.Equal(0, s));
        Assert.Equal(1, samples[481]);
    }

    [Fact]
    public void Existing_recordings_are_never_overwritten()
    {
        var first = Path.Combine(_folder, "take 001.wav");
        var second = Path.Combine(_folder, "take 002.wav.part");
        File.WriteAllText(first, "keep");
        File.WriteAllText(second, "keep");
        using var recorder = Recorder();
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.Zero);
        Capture(recorder, FrameSamples);
        File.WriteAllText(Path.Combine(_folder, "take 003.wav"), "appeared while recording");

        var result = recorder.Stop(Rate);

        Assert.Equal(Path.Combine(_folder, "take 003 (1).wav"), result.Path);
        Assert.Equal("keep", File.ReadAllText(first));
        Assert.Equal("keep", File.ReadAllText(second));
        Assert.Equal("appeared while recording", File.ReadAllText(Path.Combine(_folder, "take 003.wav")));
    }

    [Fact]
    public void The_file_being_recorded_is_already_a_playable_wav()
    {
        using var recorder = Recorder();
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.Zero);
        Capture(recorder, 5000);

        var part = Path.Combine(_folder, "take 001.wav.part");
        using (var stream = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var header = new byte[44];
            stream.ReadExactly(header);
            Assert.Equal(10000, BitConverter.ToInt32(header, 40));
        }

        var result = recorder.Stop(Rate);
        using var decoder = new FFmpegMediaBackend().OpenAudio(result.Path!);
        var block = decoder.ReadNext(TestContext.Current.CancellationToken)!;
        Assert.Equal(2, block.Channels);
    }

    [Fact]
    public void A_full_disk_stops_the_recording_and_keeps_what_fit()
    {
        using var recorder = Recorder(path => new LimitedStream(new FileStream(path, FileMode.CreateNew, FileAccess.Write), 44 + 8000));
        var failures = new List<RecordingError>();
        recorder.Failed += (_, error) => failures.Add(error);
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.Zero);

        Capture(recorder, 4000);
        Capture(recorder, 4000);
        Capture(recorder, 4000);
        var result = recorder.Stop(Rate);

        Assert.Equal([RecordingError.DiskFull], failures);
        Assert.Equal(RecordingError.DiskFull, result.Error);
        Assert.Equal(4000, Samples(result.Path!).Length);
        Assert.Equal(At(2 * FrameSamples), result.Duration);
        Assert.True(_input.Stopped);
    }

    [Fact]
    public void Unplugging_the_microphone_keeps_the_audio_captured_so_far()
    {
        using var recorder = Recorder();
        var failures = new List<RecordingError>();
        recorder.Failed += (_, error) => failures.Add(error);
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.Zero);
        Capture(recorder, 3 * FrameSamples);

        _input.Connected = false;
        Capture(recorder, 0);
        Capture(recorder, 0);
        var result = recorder.Stop(Rate);

        Assert.Equal([RecordingError.DeviceLost], failures);
        Assert.Equal(At(3 * FrameSamples), result.Duration);
        Assert.Equal(3 * FrameSamples, Samples(result.Path!).Length);
    }

    [Fact]
    public void The_failure_handler_may_dispose_the_recorder_from_the_recording_thread()
    {
        using var released = new ManualResetEventSlim();
        var recorder = new VoiceRecorder(_input);
        recorder.Failed += (_, _) =>
        {
            recorder.Dispose();
            released.Set();
        };

        _input.Connected = false;

        Assert.True(released.Wait(5000, TestContext.Current.CancellationToken));
        Assert.True(_input.Disposed);
    }

    [Fact]
    public void Without_a_microphone_opening_fails_and_nothing_is_created()
    {
        var error = Assert.Throws<RecordingException>(() =>
            VoiceRecorder.Open(() => throw new InvalidOperationException("no device"), startThread: false));

        Assert.Equal(RecordingError.DeviceUnavailable, error.Error);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    [Fact]
    public void A_folder_that_cannot_be_written_is_reported()
    {
        using var recorder = Recorder();

        var error = Assert.Throws<RecordingException>(() =>
            recorder.Begin(Path.Combine(_folder, "missing"), "take", MediaTime.Zero, null, TimeSpan.Zero));

        Assert.Equal(RecordingError.WriteFailed, error.Error);
    }

    [Fact]
    public void Stopping_before_anything_was_captured_leaves_no_file()
    {
        using var recorder = Recorder();
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.Zero);

        var result = recorder.Stop(Rate);

        Assert.Null(result.Path);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    [Fact]
    public void Disposing_while_recording_keeps_the_file_and_releases_the_device()
    {
        var recorder = Recorder();
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.Zero);
        Capture(recorder, FrameSamples);

        recorder.Dispose();
        recorder.Dispose();

        Assert.True(Samples(Path.Combine(_folder, "take 001.wav")).Length >= FrameSamples);
        Assert.True(_input.Disposed);
    }

    [Fact]
    public void The_recording_thread_reads_the_device_on_its_own()
    {
        using var recorder = new VoiceRecorder(_input);
        recorder.Begin(_folder, "take", MediaTime.Zero, null, TimeSpan.Zero);
        _input.Capture(FrameSamples);

        var deadline = Environment.TickCount64 + 5000;
        while (recorder.Recorded < At(FrameSamples))
        {
            Assert.True(Environment.TickCount64 < deadline, "timed out");
            Thread.Sleep(5);
        }

        Assert.InRange(recorder.TakePeak(), 0.05f, 0.07f);
        Assert.Equal(At(FrameSamples), recorder.Stop(Rate).Duration);
    }

    private sealed class FakeClock : IPlaybackClock
    {
        public MediaTime Now { get; set; }

        public MediaTime Position => Now;

        public bool IsRunning { get; private set; }

        public int Speed => 1;

        public void Start(MediaTime from, int speed = 1)
        {
            Now = from;
            IsRunning = true;
        }

        public void Pause() => IsRunning = false;

        public void Seek(MediaTime position) => Now = position;
    }

    private sealed class FakeAudioInput : IAudioInput
    {
        private readonly Lock _gate = new();
        private long _produced;
        private long _read;

        public bool Connected { get; set; } = true;

        public bool Stopped { get; private set; }

        public bool Disposed { get; private set; }

        public bool IsConnected => Connected;

        public int AvailableFrames
        {
            get
            {
                lock (_gate)
                {
                    return (int)(_produced - _read);
                }
            }
        }

        public void Capture(int frames)
        {
            lock (_gate)
            {
                _produced += frames;
            }
        }

        public void StartCapture()
        {
        }

        public int Read(Span<short> destination)
        {
            lock (_gate)
            {
                var count = (int)Math.Min(_produced - _read, destination.Length);
                for (var i = 0; i < count; i++)
                {
                    destination[i] = (short)(_read++ % 30000);
                }

                return count;
            }
        }

        public void StopCapture() => Stopped = true;

        public void Dispose() => Disposed = true;
    }

    /// <summary>Behaves like a full disk once the file would grow past <paramref name="capacity"/> bytes.</summary>
    private sealed class LimitedStream(FileStream inner, long capacity) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => true;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            var room = (int)Math.Max(0, capacity - inner.Position);
            if (buffer.Length > room)
            {
                inner.Write(buffer[..room]);
                throw new IOException("No space left on device", unchecked((int)0x80070070));
            }

            inner.Write(buffer);
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        protected override void Dispose(bool disposing)
        {
            inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
