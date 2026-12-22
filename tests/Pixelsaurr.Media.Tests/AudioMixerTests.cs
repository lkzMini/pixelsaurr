using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.Media.Tests;

public class AudioMixerTests
{
    private const string PathA = "/synthetic/a.wav";
    private const string PathB = "/synthetic/b.wav";
    private const string PathC = "/synthetic/c.wav";
    private const string VideoPath = "/synthetic/video.mp4";

    [Fact]
    public void Mixes_one_clip_with_unity_gain_and_silence_outside()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 2000);
        track.Clips = [MakeClip(media, 0, 0, 1000)];
        var library = new FakeLibrary().Add(PathA, 2000, 0.5f, -0.25f);
        using var mixer = CreateMixer(document, library);

        var block = mixer.Mix(0, 1000);

        Assert.Equal(AudioFormat.SampleRate, block.SampleRate);
        Assert.Equal(AudioFormat.Channels, block.Channels);
        Assert.Equal(MediaTime.Zero, block.Timestamp);
        AssertConstant(block, 0.5f, -0.25f);
        AssertConstant(mixer.Mix(1000, 500), 0f, 0f);
    }

    [Fact]
    public void Source_offset_and_timeline_position_map_exactly()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 10000);
        track.Clips = [MakeClip(media, start: 5000, sourceIn: 2000, duration: 1000)];
        var library = new FakeLibrary().Add(PathA, 10000, n => n / 100000f, n => -n / 100000f);
        using var mixer = CreateMixer(document, library);

        var full = mixer.Mix(5000, 1000);
        for (var i = 0; i < 1000; i++)
        {
            Assert.Equal((2000 + i) / 100000f, full.Samples[i * 2], 6);
            Assert.Equal(-(2000 + i) / 100000f, full.Samples[i * 2 + 1], 6);
        }

        var partial = mixer.Mix(4500, 1000);
        for (var i = 0; i < 500; i++)
        {
            Assert.Equal(0f, partial.Samples[i * 2], 6);
        }

        for (var i = 0; i < 500; i++)
        {
            Assert.Equal((2000 + i) / 100000f, partial.Samples[(500 + i) * 2], 6);
        }
    }

    [Fact]
    public void Sequential_blocks_equal_one_full_mix()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 5000);
        track.Clips = [MakeClip(media, 0, 0, 5000)];
        var library = new FakeLibrary().Add(PathA, 5000, n => n / 10000f, n => (n % 100) / 100f);
        using var mixer = CreateMixer(document, library);

        var first = mixer.Mix(0, 3000);
        var second = mixer.Mix(3000, 2000);
        var whole = mixer.Mix(0, 5000);

        Assert.Equal(MediaTime.Zero, first.Timestamp);
        Assert.Equal(At(3000), second.Timestamp);
        float[] joined = [.. first.Samples, .. second.Samples];
        Assert.Equal(joined, whole.Samples);
    }

    [Fact]
    public void MixInto_writes_the_same_samples_as_Mix_and_leaves_the_rest_untouched()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 2000);
        track.Clips = [MakeClip(media, 0, 0, 2000)];
        var library = new FakeLibrary().Add(PathA, 2000, n => n / 5000f, n => -n / 5000f);
        using var mixer = CreateMixer(document, library);
        var destination = new float[1000 * 2 + 7];
        Array.Fill(destination, 99f);

        mixer.MixInto(0, 1000, destination);
        var expected = mixer.Mix(0, 1000).Samples;

        Assert.Equal(expected, destination[..2000]);
        Assert.All(destination[2000..], v => Assert.Equal(99f, v));
    }

    [Fact]
    public void Track_and_clip_volume_multiply()
    {
        var (document, track) = NewDocument();
        track.Volume = 0.5;
        var media = AddMedia(document, PathA, 1000);
        track.Clips = [MakeClip(media, 0, 0, 1000, volume: 0.5)];
        var library = new FakeLibrary().Add(PathA, 1000, 0.8f, -0.4f);

        var block = MixOnce(document, library, 0, 1000);

        AssertConstant(block, 0.2f, -0.1f);
    }

    [Fact]
    public void Muted_track_is_silent_and_other_tracks_still_play()
    {
        var (document, first) = NewDocument();
        var second = AddAudioTrack(document, "A2");
        first.IsMuted = true;
        var mediaA = AddMedia(document, PathA, 1000);
        var mediaB = AddMedia(document, PathB, 1000);
        first.Clips = [MakeClip(mediaA, 0, 0, 1000)];
        second.Clips = [MakeClip(mediaB, 0, 0, 1000)];
        var library = new FakeLibrary()
            .Add(PathA, 1000, 0.4f, 0.4f)
            .Add(PathB, 1000, 0.3f, 0.3f);

        AssertConstant(MixOnce(document, library, 0, 1000), 0.3f, 0.3f);

        first.IsMuted = false;
        AssertConstant(MixOnce(document, library, 0, 1000), 0.7f, 0.7f);
    }

    [Fact]
    public void Solo_plays_only_solo_tracks_and_mute_still_wins()
    {
        var (document, first) = NewDocument();
        var second = AddAudioTrack(document, "A2");
        var third = AddAudioTrack(document, "A3");
        var mediaA = AddMedia(document, PathA, 1000);
        var mediaB = AddMedia(document, PathB, 1000);
        var mediaC = AddMedia(document, PathC, 1000);
        first.Clips = [MakeClip(mediaA, 0, 0, 1000)];
        second.Clips = [MakeClip(mediaB, 0, 0, 1000)];
        third.Clips = [MakeClip(mediaC, 0, 0, 1000)];
        var library = new FakeLibrary()
            .Add(PathA, 1000, 0.2f, 0.2f)
            .Add(PathB, 1000, 0.4f, 0.4f)
            .Add(PathC, 1000, 0.1f, 0.1f);

        second.IsSolo = true;
        third.IsSolo = true;
        third.IsMuted = true;
        AssertConstant(MixOnce(document, library, 0, 1000), 0.4f, 0.4f);

        third.IsMuted = false;
        AssertConstant(MixOnce(document, library, 0, 1000), 0.5f, 0.5f);

        second.IsSolo = false;
        third.IsSolo = false;
        AssertConstant(MixOnce(document, library, 0, 1000), 0.7f, 0.7f);
    }

    [Fact]
    public void Fade_in_and_fade_out_are_linear()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 1000);
        track.Clips = [MakeClip(media, 0, 0, 1000, fadeIn: 100, fadeOut: 200)];
        var library = new FakeLibrary().Add(PathA, 1000, 1f, 1f);

        var block = MixOnce(document, library, 0, 1000);

        Assert.Equal(0f, block.Samples[0], 5);
        Assert.Equal(0.5f, block.Samples[50 * 2], 5);
        Assert.Equal(0.99f, block.Samples[99 * 2], 5);
        Assert.Equal(1f, block.Samples[100 * 2], 5);
        Assert.Equal(1f, block.Samples[800 * 2], 5);
        Assert.Equal(0.995f, block.Samples[801 * 2], 5);
        Assert.Equal(0.5f, block.Samples[900 * 2], 5);
        Assert.Equal(0.005f, block.Samples[999 * 2], 5);
        Assert.Equal(0.5f, block.Samples[50 * 2 + 1], 5);
    }

    [Fact]
    public void Overlapping_fades_multiply()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 1000);
        track.Clips = [MakeClip(media, 0, 0, 1000, fadeIn: 600, fadeOut: 600)];
        var library = new FakeLibrary().Add(PathA, 1000, 1f, 1f);

        var block = MixOnce(document, library, 0, 1000);

        Assert.Equal(0f, block.Samples[0], 5);
        Assert.Equal(0.694444f, block.Samples[500 * 2], 5);
        Assert.Equal(1f / 600, block.Samples[999 * 2], 5);
    }

    [Fact]
    public void Fades_longer_than_the_clip_are_clamped()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 1000);
        track.Clips = [MakeClip(media, 0, 0, 1000, fadeIn: 2000)];
        var library = new FakeLibrary().Add(PathA, 1000, 1f, 1f);

        var block = MixOnce(document, library, 0, 1000);

        Assert.Equal(0f, block.Samples[0], 5);
        Assert.Equal(0.5f, block.Samples[500 * 2], 5);
        Assert.Equal(0.999f, block.Samples[999 * 2], 5);
    }

    [Fact]
    public void Tracks_sum_without_clipping()
    {
        var (document, first) = NewDocument();
        var second = AddAudioTrack(document, "A2");
        var mediaA = AddMedia(document, PathA, 1000);
        var mediaB = AddMedia(document, PathB, 1000);
        first.Clips = [MakeClip(mediaA, 0, 0, 1000)];
        second.Clips = [MakeClip(mediaB, 0, 0, 1000)];
        var library = new FakeLibrary()
            .Add(PathA, 1000, 0.8f, -0.8f)
            .Add(PathB, 1000, 0.8f, -0.8f);

        var block = MixOnce(document, library, 0, 1000);

        AssertConstant(block, 1.6f, -1.6f);
    }

    [Fact]
    public void Linked_audio_of_a_video_is_mixed_once_before_and_after_separating_audio()
    {
        var (document, _) = NewDocument();
        var video = new MediaReference(MediaKind.Video, VideoPath, properties: new MediaProperties(
            At(48000),
            "mp4",
            new VideoStreamProperties("h264", 1920, 1080, FrameRate.Fps30),
            new AudioStreamProperties("aac", 48000, 2)));
        document.Media.Add(video);
        var library = new FakeLibrary().Add(VideoPath, 48000, 0.3f, 0.3f);

        Apply(document, TimelineEditor.AddMedia(document, video));
        AssertConstant(MixOnce(document, library, 0, 1000), 0.3f, 0.3f);

        var videoClip = Assert.Single(document.Tracks[0].Clips);
        Apply(document, TimelineEditor.SeparateAudio(document, videoClip.Id));
        AssertConstant(MixOnce(document, library, 0, 1000), 0.3f, 0.3f);
    }

    [Fact]
    public void Source_shorter_than_the_clip_is_silent_after_it_ends()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 500);
        track.Clips = [MakeClip(media, 0, 0, 1000)];
        var library = new FakeLibrary().Add(PathA, 500, 0.5f, 0.5f);

        var block = MixOnce(document, library, 0, 1000);

        for (var i = 0; i < 1000; i++)
        {
            var expected = i < 500 ? 0.5f : 0f;
            Assert.Equal(expected, block.Samples[i * 2], 5);
        }
    }

    [Fact]
    public void Clip_starting_between_samples_uses_the_nearest_sample()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 5000);
        var start = FrameRate.Fps2997.FrameToTime(1);
        track.Clips = [new Clip(Guid.NewGuid(), media.Id, start, MediaTime.Zero, At(1000))];
        var library = new FakeLibrary().Add(PathA, 5000, n => n / 10000f, n => n / 10000f);
        using var mixer = CreateMixer(document, library);

        var block = mixer.Mix(1600, 4);

        Assert.Equal(0f, block.Samples[0], 6);
        Assert.Equal(0f, block.Samples[2], 6);
        Assert.Equal(0f, block.Samples[4], 6);
        Assert.Equal(1 / 10000f, block.Samples[6], 6);
    }

    [Fact]
    public void Missing_file_is_silent_and_open_is_attempted_once()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 1000);
        track.Clips = [MakeClip(media, 0, 0, 1000)];
        var library = new FakeLibrary();
        using var mixer = CreateMixer(document, library);

        AssertConstant(mixer.Mix(0, 1000), 0f, 0f);
        AssertConstant(mixer.Mix(0, 1000), 0f, 0f);
        Assert.Single(library.OpenCalls);
    }

    [Fact]
    public void Decoders_are_reused_and_closed_on_dispose()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 2000);
        track.Clips = [MakeClip(media, 0, 0, 2000)];
        var library = new FakeLibrary().Add(PathA, 2000, 0.5f, 0.5f);
        var mixer = CreateMixer(document, library);

        mixer.Mix(0, 1000);
        mixer.Mix(1000, 1000);

        var decoder = Assert.Single(library.Opened);
        Assert.False(decoder.Disposed);
        mixer.Dispose();
        Assert.True(decoder.Disposed);
    }

    [Fact]
    public void Clips_about_to_start_are_opened_one_at_a_time_before_they_are_heard()
    {
        var (document, first) = NewDocument();
        var second = AddAudioTrack(document, "A2");
        var media = AddMedia(document, PathA, 1000);
        first.Clips = [MakeClip(media, 4000, 0, 1000)];
        second.Clips = [MakeClip(media, 4000, 0, 1000), MakeClip(media, 400_000, 0, 1000)];
        var library = new FakeLibrary().Add(PathA, 1000, 0.5f, 0.5f);
        using var mixer = CreateMixer(document, library);

        AssertConstant(mixer.Mix(0, 1000), 0f, 0f);
        Assert.Single(library.Opened);
        mixer.Mix(1000, 1000);
        mixer.Mix(2000, 1000);
        Assert.Equal(2, library.Opened.Count);
        AssertConstant(mixer.Mix(4000, 1000), 1f, 1f);
        Assert.Equal(2, library.Opened.Count);
    }

    [Fact]
    public void Least_recently_used_decoder_is_closed_when_over_the_limit()
    {
        var (document, first) = NewDocument();
        var second = AddAudioTrack(document, "A2");
        var third = AddAudioTrack(document, "A3");
        var mediaA = AddMedia(document, PathA, 1000);
        var mediaB = AddMedia(document, PathB, 1000);
        var mediaC = AddMedia(document, PathC, 1000);
        first.Clips = [MakeClip(mediaA, 0, 0, 1000)];
        second.Clips = [MakeClip(mediaB, 0, 0, 1000)];
        third.Clips = [MakeClip(mediaC, 0, 0, 1000)];
        var library = new FakeLibrary()
            .Add(PathA, 1000, 0.2f, 0.2f)
            .Add(PathB, 1000, 0.3f, 0.3f)
            .Add(PathC, 1000, 0.4f, 0.4f);
        using var mixer = CreateMixer(document, library, maxOpenDecoders: 2);

        var block = mixer.Mix(0, 1000);

        AssertConstant(block, 0.9f, 0.9f);
        Assert.Equal(3, library.Opened.Count);
        Assert.True(library.Opened[0].Disposed);
        Assert.False(library.Opened[1].Disposed);
        Assert.False(library.Opened[2].Disposed);
    }

    [Fact]
    public void Cancellation_stops_the_mix()
    {
        var (document, track) = NewDocument();
        var media = AddMedia(document, PathA, 1000);
        track.Clips = [MakeClip(media, 0, 0, 1000)];
        var library = new FakeLibrary().Add(PathA, 1000, 0.5f, 0.5f);
        using var mixer = CreateMixer(document, library);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => mixer.Mix(0, 100, cancellation.Token));
    }

    private static MediaTime At(long samples) => MediaTime.FromRational(samples, 1, AudioFormat.SampleRate);

    private static (VideoDocument Document, Track AudioTrack) NewDocument()
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, FrameRate.Fps30), "V1", "A1");
        return (document, document.Tracks[1]);
    }

    private static Track AddAudioTrack(VideoDocument document, string name)
    {
        var track = new Track(TrackKind.Audio, name);
        document.Tracks.Add(track);
        return track;
    }

    private static MediaReference AddMedia(VideoDocument document, string path, long lengthSamples)
    {
        var media = new MediaReference(
            MediaKind.Audio,
            path,
            properties: new MediaProperties(At(lengthSamples), "wav", null, new AudioStreamProperties("pcm_f32le", 48000, 2)));
        document.Media.Add(media);
        return media;
    }

    private static Clip MakeClip(
        MediaReference media,
        long start,
        long sourceIn,
        long duration,
        double volume = 1,
        long fadeIn = 0,
        long fadeOut = 0) =>
        new(Guid.NewGuid(), media.Id, At(start), At(sourceIn), At(duration))
        {
            Volume = volume,
            FadeIn = At(fadeIn),
            FadeOut = At(fadeOut),
        };

    private static AudioMixer CreateMixer(VideoDocument document, FakeLibrary library, int maxOpenDecoders = 16) =>
        new(AudioTimeline.From(document), library.Open, maxOpenDecoders);

    private static AudioBlock MixOnce(VideoDocument document, FakeLibrary library, long start, int count)
    {
        using var mixer = CreateMixer(document, library);
        return mixer.Mix(start, count);
    }

    private static void Apply(VideoDocument document, TimelineEdit edit) =>
        new TimelineEditCommand(document, edit, "test").Execute();

    private static void AssertConstant(AudioBlock block, float left, float right)
    {
        for (var i = 0; i < block.FrameCount; i++)
        {
            Assert.Equal(left, block.Samples[i * 2], 5);
            Assert.Equal(right, block.Samples[i * 2 + 1], 5);
        }
    }

    private sealed record SyntheticSource(long Length, Func<long, float> Left, Func<long, float> Right);

    private sealed class FakeLibrary
    {
        private readonly Dictionary<string, SyntheticSource> _sources = [];

        public List<string> OpenCalls { get; } = [];

        public List<SyntheticDecoder> Opened { get; } = [];

        public FakeLibrary Add(string path, long length, float left, float right) =>
            Add(path, length, _ => left, _ => right);

        public FakeLibrary Add(string path, long length, Func<long, float> left, Func<long, float> right)
        {
            _sources[path] = new SyntheticSource(length, left, right);
            return this;
        }

        public IAudioDecoder Open(string path)
        {
            OpenCalls.Add(path);
            if (!_sources.TryGetValue(path, out var source))
            {
                throw new MediaException(MediaError.FileNotFound, path);
            }

            var decoder = new SyntheticDecoder(source);
            Opened.Add(decoder);
            return decoder;
        }
    }

    private sealed class SyntheticDecoder : IAudioDecoder
    {
        private const int BlockFrames = 2048;
        private readonly SyntheticSource _source;
        private long _next;

        public SyntheticDecoder(SyntheticSource source)
        {
            _source = source;
            Stream = new AudioStreamInfo(
                0,
                "synthetic",
                AudioFormat.SampleRate,
                AudioFormat.Channels,
                MediaTime.FromRational(source.Length, 1, AudioFormat.SampleRate));
        }

        public AudioStreamInfo Stream { get; }

        public int SampleRate => AudioFormat.SampleRate;

        public int Channels => AudioFormat.Channels;

        public bool Disposed { get; private set; }

        public AudioBlock? ReadNext(CancellationToken cancellationToken = default)
        {
            var block = ReadAt(MediaTime.FromRational(_next, 1, AudioFormat.SampleRate), cancellationToken);
            if (block is not null)
            {
                _next += block.FrameCount;
            }

            return block;
        }

        public AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = Math.Max(0, position.ToRational(1, AudioFormat.SampleRate));
            if (start >= _source.Length)
            {
                return null;
            }

            var frames = (int)Math.Min(BlockFrames, _source.Length - start);
            var samples = new float[frames * AudioFormat.Channels];
            for (var i = 0; i < frames; i++)
            {
                samples[i * 2] = _source.Left(start + i);
                samples[i * 2 + 1] = _source.Right(start + i);
            }

            return new AudioBlock(MediaTime.FromRational(start, 1, AudioFormat.SampleRate), AudioFormat.SampleRate, AudioFormat.Channels, samples);
        }

        public void Dispose() => Disposed = true;
    }
}
