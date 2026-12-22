using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.FFmpeg;

namespace Pixelsaurr.Media.Tests;

public sealed class WaveformTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pixelsaurr-waveform-tests-" + Guid.NewGuid().ToString("N"));

    public WaveformTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Builds_min_and_max_peaks_per_bucket_and_reuses_the_cache()
    {
        var file = Path.Combine(_root, "signal.wav");
        File.WriteAllBytes(file, [0]);
        var duration = MediaTime.FromSeconds(1);
        var cache = Path.Combine(_root, "cache");
        var backend = new StubBackend(() => new PatternDecoder(48000, n => n < 24000 ? 0.75f : -0.5f, _ => -0.25f));
        var builder = new WaveformBuilder(backend, cache);

        var waveform = builder.Build(file, duration);

        Assert.NotNull(waveform);
        Assert.Equal(50, waveform.BucketCount);
        Assert.Equal(50, waveform.Min.Length);
        Assert.Equal(50, waveform.Max.Length);
        for (var bucket = 0; bucket < 25; bucket++)
        {
            Assert.Equal(-0.25f, waveform.Min[bucket]);
            Assert.Equal(0.75f, waveform.Max[bucket]);
        }

        for (var bucket = 25; bucket < 50; bucket++)
        {
            Assert.Equal(-0.5f, waveform.Min[bucket]);
            Assert.Equal(-0.25f, waveform.Max[bucket]);
        }

        Assert.True(File.Exists(waveform.Path));
        Assert.StartsWith(Path.Combine(cache, "waveforms"), waveform.Path, StringComparison.Ordinal);
        Assert.Equal(1, backend.OpenAudioCalls);

        var cached = builder.Build(file, duration);
        Assert.NotNull(cached);
        Assert.Equal(waveform.Path, cached.Path);
        Assert.Equal(1, backend.OpenAudioCalls);

        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
        var rebuilt = builder.Build(file, duration);
        Assert.NotNull(rebuilt);
        Assert.NotEqual(waveform.Path, rebuilt.Path);
        Assert.Equal(2, backend.OpenAudioCalls);
    }

    [Fact]
    public void Missing_empty_or_undecodable_files_return_null()
    {
        var cache = Path.Combine(_root, "cache");
        var backend = new StubBackend(() => throw new MediaException(MediaError.NoAudioStream, "synthetic"));
        var builder = new WaveformBuilder(backend, cache);

        Assert.Null(builder.Build(Path.Combine(_root, "missing.wav"), MediaTime.FromSeconds(1)));
        var file = Path.Combine(_root, "silent.wav");
        File.WriteAllBytes(file, [0]);
        Assert.Null(builder.Build(file, MediaTime.Zero));
        Assert.Equal(0, backend.OpenAudioCalls);
        Assert.Null(builder.Build(file, MediaTime.FromSeconds(1)));
        Assert.Equal(1, backend.OpenAudioCalls);

        var emptyBackend = new StubBackend(() => new PatternDecoder(0, _ => 0, _ => 0));
        Assert.Null(new WaveformBuilder(emptyBackend, cache).Build(file, MediaTime.FromSeconds(1)));
    }

    [Fact]
    public void Cancellation_stops_the_build()
    {
        var file = Path.Combine(_root, "signal.wav");
        File.WriteAllBytes(file, [0]);
        var backend = new StubBackend(() => new PatternDecoder(48000, _ => 0.5f, _ => -0.5f));
        var builder = new WaveformBuilder(backend, Path.Combine(_root, "cache"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => builder.Build(file, MediaTime.FromSeconds(1), cancellation.Token));
        Assert.Equal(0, backend.OpenAudioCalls);
    }

    [Fact]
    public void Bucket_count_is_clamped_and_bucket_lookup_clamps_times()
    {
        Assert.Equal(0, Waveform.BucketCountFor(MediaTime.Zero));
        Assert.Equal(Waveform.MinBuckets, Waveform.BucketCountFor(MediaTime.FromSeconds(0.01)));
        Assert.Equal(75, Waveform.BucketCountFor(MediaTime.FromSeconds(1.5)));
        Assert.Equal(Waveform.MaxBuckets, Waveform.BucketCountFor(MediaTime.FromSeconds(3 * 60 * 60)));
        var waveform = new Waveform("x.wave", MediaTime.FromSeconds(1.5), 75, new float[75], new float[75]);

        Assert.Equal(0, waveform.BucketAt(MediaTime.FromSeconds(-1)));
        Assert.Equal(0, waveform.BucketAt(MediaTime.Zero));
        Assert.Equal(25, waveform.BucketAt(MediaTime.FromSeconds(0.5)));
        Assert.Equal(74, waveform.BucketAt(MediaTime.FromSeconds(1.5)));
        Assert.Equal(74, waveform.BucketAt(MediaTime.FromSeconds(99)));
    }

    [Fact]
    public void An_hour_keeps_its_detail_and_any_stretch_of_it_sums_up_exactly()
    {
        var random = new Random(3);
        var count = Waveform.BucketCountFor(MediaTime.FromSeconds(3600));
        Assert.Equal(3600 * Waveform.BucketsPerSecond, count);
        var min = Enumerable.Range(0, count).Select(_ => -random.NextSingle()).ToArray();
        var max = Enumerable.Range(0, count).Select(_ => random.NextSingle()).ToArray();
        var waveform = new Waveform("x.wave", MediaTime.FromSeconds(3600), count, min, max);
        waveform.Set(100, 0, 0);
        waveform.Set(count - 1, -1, 1);

        foreach (var (first, last) in new[] { (0, 0), (0, 63), (1, 64), (63, 200), (64, 127), (100, 100), (500, 5000), (count - 70, count - 1), (0, count - 1) })
        {
            Assert.Equal((min[first..(last + 1)].Min(), max[first..(last + 1)].Max()), waveform.Range(first, last));
        }
    }

    private sealed class StubBackend(Func<IAudioDecoder> open) : IMediaBackend
    {
        public int OpenAudioCalls { get; private set; }

        public MediaInfo Probe(string path) => throw new NotSupportedException();

        public IVideoDecoder OpenVideo(string path, VideoDecodeOptions options) => throw new NotSupportedException();

        public IAudioDecoder OpenAudio(string path)
        {
            OpenAudioCalls++;
            return open();
        }
    }

    private sealed class PatternDecoder(int frames, Func<long, float> left, Func<long, float> right) : IAudioDecoder
    {
        private long _next;

        public AudioStreamInfo Stream =>
            new(0, "synthetic", AudioFormat.SampleRate, AudioFormat.Channels, MediaTime.FromRational(frames, 1, AudioFormat.SampleRate));

        public int SampleRate => AudioFormat.SampleRate;

        public int Channels => AudioFormat.Channels;

        public AudioBlock? ReadNext(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_next >= frames)
            {
                return null;
            }

            var count = (int)Math.Min(1024, frames - _next);
            var samples = new float[count * AudioFormat.Channels];
            for (var i = 0; i < count; i++)
            {
                samples[i * 2] = left(_next + i);
                samples[i * 2 + 1] = right(_next + i);
            }

            var timestamp = MediaTime.FromRational(_next, 1, AudioFormat.SampleRate);
            _next += count;
            return new AudioBlock(timestamp, AudioFormat.SampleRate, AudioFormat.Channels, samples);
        }

        public AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}

public class WaveformIntegrationTests(SampleMedia sample) : IClassFixture<SampleMedia>
{
    [Fact]
    public void Builds_peaks_from_wav_resampled_audio_and_video_audio()
    {
        var cache = Path.Combine(Path.GetTempPath(), "pixelsaurr-waveform-integration-" + Guid.NewGuid().ToString("N"));
        try
        {
            var builder = new WaveformBuilder(new FFmpegMediaBackend(), cache);
            var duration = MediaTime.FromRational(SampleMedia.AudioPatternFrames, 1, AudioFormat.SampleRate);
            var pattern = builder.Build(sample.AudioPatternPath, duration);

            Assert.NotNull(pattern);
            Assert.Equal(75, pattern.BucketCount);
            Assert.Equal(0f, pattern.Min[0], 3);
            Assert.Equal(0.959f, pattern.Max[0], 3);
            Assert.Equal(0f, pattern.Min[1], 3);
            Assert.Equal(0.999f, pattern.Max[1], 3);

            var resampled = builder.Build(sample.Audio44100Path, MediaTime.FromRational(SampleMedia.Audio44100Frames, 1, 44100));
            Assert.NotNull(resampled);
            Assert.Equal(75, resampled.BucketCount);
            Assert.Contains(resampled.Max, value => value > 0.9f);

            var video = builder.Build(sample.VideoPath, SampleMedia.Duration);
            Assert.NotNull(video);
            Assert.Equal(100, video.BucketCount);
            Assert.Contains(video.Max, value => value > 0.05f);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }
}
