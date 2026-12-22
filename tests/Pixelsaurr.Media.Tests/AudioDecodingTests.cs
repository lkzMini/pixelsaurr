using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.FFmpeg;

namespace Pixelsaurr.Media.Tests;

public class AudioDecodingTests(SampleMedia sample) : IClassFixture<SampleMedia>
{
    private static readonly MediaTime OneSecond = new(MediaTime.TicksPerSecond);

    private readonly IMediaBackend _backend = new FFmpegMediaBackend();

    [Fact]
    public void Decodes_lossless_wav_as_48k_stereo_float()
    {
        using var decoder = _backend.OpenAudio(sample.AudioPatternPath);

        Assert.Equal(48000, decoder.SampleRate);
        Assert.Equal(2, decoder.Channels);
        Assert.Equal("pcm_f32le", decoder.Stream.Codec);

        var total = 0L;
        AudioBlock? block;
        while ((block = decoder.ReadNext(TestContext.Current.CancellationToken)) is not null)
        {
            Assert.Equal(48000, block.SampleRate);
            Assert.Equal(2, block.Channels);
            Assert.Equal(MediaTime.FromRational(total, 1, 48000), block.Timestamp);
            AssertMatchesPattern(block, total);
            total += block.FrameCount;
        }

        Assert.Equal(SampleMedia.AudioPatternFrames, total);
    }

    [Fact]
    public void ReadAt_starts_at_the_requested_sample_in_any_order()
    {
        using var decoder = _backend.OpenAudio(sample.AudioPatternPath);
        var cancellation = TestContext.Current.CancellationToken;
        long[] positions = [0, 1, 12345, 47999, 48000, 71999, 500, 30000, 0, 24000];

        foreach (var position in positions)
        {
            var time = MediaTime.FromRational(position, 1, 48000);

            var block = decoder.ReadAt(time, cancellation);

            Assert.NotNull(block);
            Assert.Equal(time, block.Timestamp);
            AssertMatchesPattern(block, position);
        }
    }

    [Fact]
    public void Reading_the_same_position_twice_returns_the_same_samples()
    {
        using var decoder = _backend.OpenAudio(sample.AudioPatternPath);
        var time = MediaTime.FromRational(20000, 1, 48000);

        var first = decoder.ReadAt(time, TestContext.Current.CancellationToken);
        var second = decoder.ReadAt(time, TestContext.Current.CancellationToken);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.Timestamp, second.Timestamp);
        Assert.Equal(first.Samples, second.Samples);
    }

    [Fact]
    public void Sequential_reads_match_a_cold_seek_to_each_position()
    {
        using var sequential = _backend.OpenAudio(sample.AudioPatternPath);

        for (var position = 0; position < SampleMedia.AudioPatternFrames; position += 12000)
        {
            var time = MediaTime.FromRational(position, 1, 48000);
            using var cold = _backend.OpenAudio(sample.AudioPatternPath);

            var a = sequential.ReadAt(time, TestContext.Current.CancellationToken);
            var b = cold.ReadAt(time, TestContext.Current.CancellationToken);

            Assert.NotNull(a);
            Assert.NotNull(b);
            Assert.Equal(b.Timestamp, a.Timestamp);
            Assert.Equal(b.Samples, a.Samples);
        }
    }

    [Fact]
    public void Resamples_44100_to_48k()
    {
        using var decoder = _backend.OpenAudio(sample.Audio44100Path);

        Assert.Equal(48000, decoder.SampleRate);
        Assert.Equal(2, decoder.Channels);

        var total = 0L;
        while (decoder.ReadNext(TestContext.Current.CancellationToken) is { } block)
        {
            total += block.FrameCount;
        }

        Assert.InRange(total, 72000 - 16, 72000 + 16);
    }

    [Fact]
    public void Seeks_in_resampled_audio_land_on_the_requested_time()
    {
        using var decoder = _backend.OpenAudio(sample.Audio44100Path);

        foreach (var seconds in new[] { 0.25, 1.0, 0.5, 1.25, 0.0 })
        {
            var time = MediaTime.FromSeconds(seconds);

            var block = decoder.ReadAt(time, TestContext.Current.CancellationToken);

            Assert.NotNull(block);
            Assert.Equal(time, block.Timestamp);
            Assert.True(block.FrameCount > 0);
        }
    }

    [Fact]
    public void Decodes_the_audio_stream_of_a_video_file()
    {
        using var decoder = _backend.OpenAudio(sample.VideoPath);

        Assert.Equal(48000, decoder.SampleRate);
        Assert.Equal(2, decoder.Channels);
        Assert.Equal("aac", decoder.Stream.Codec);

        var block = decoder.ReadAt(OneSecond, TestContext.Current.CancellationToken);

        Assert.NotNull(block);
        Assert.Equal(OneSecond, block.Timestamp);
        Assert.True(block.FrameCount > 0);
    }

    [Fact]
    public void Before_the_start_returns_samples_from_zero()
    {
        using var decoder = _backend.OpenAudio(sample.AudioPatternPath);

        var block = decoder.ReadAt(-OneSecond, TestContext.Current.CancellationToken);

        Assert.NotNull(block);
        Assert.Equal(MediaTime.Zero, block.Timestamp);
        AssertMatchesPattern(block, 0);
    }

    [Fact]
    public void Past_the_end_returns_null()
    {
        using var decoder = _backend.OpenAudio(sample.AudioPatternPath);

        Assert.Null(decoder.ReadAt(OneSecond * 5, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Video_only_file_has_no_audio_stream()
    {
        var ex = Assert.Throws<MediaException>(() => _backend.OpenAudio(sample.LongGopPath));

        Assert.Equal(MediaError.NoAudioStream, ex.Error);
    }

    [Fact]
    public void Cancellation_stops_a_seek()
    {
        using var decoder = _backend.OpenAudio(sample.AudioPatternPath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(
            () => decoder.ReadAt(OneSecond, cancellation.Token));
    }

    private static void AssertMatchesPattern(AudioBlock block, long start)
    {
        for (var i = 0; i < block.FrameCount; i++)
        {
            Assert.Equal(SampleMedia.PatternLeft((int)(start + i)), block.Samples[i * 2], 5);
            Assert.Equal(SampleMedia.PatternRight((int)(start + i)), block.Samples[i * 2 + 1], 5);
        }
    }
}
