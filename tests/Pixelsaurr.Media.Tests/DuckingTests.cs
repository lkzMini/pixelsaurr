using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.Media.Tests;

public sealed class DuckingTests
{
    private static MediaTime Seconds(double value) => MediaTime.FromSeconds(value);

    private sealed class Constant(float value) : IAudioDecoder
    {
        private long _next;

        public AudioStreamInfo Stream => new(0, "x", AudioFormat.SampleRate, 2, MediaTime.Zero);

        public int SampleRate => AudioFormat.SampleRate;

        public int Channels => AudioFormat.Channels;

        public AudioBlock? ReadNext(CancellationToken cancellationToken = default) => Read(_next);

        public AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default) => Read(position.ToRational(1, SampleRate));

        public void Dispose()
        {
        }

        private AudioBlock Read(long start)
        {
            _next = start + 1024;
            var samples = new float[1024 * Channels];
            Array.Fill(samples, value);
            return new AudioBlock(MediaTime.FromRational(start, 1, SampleRate), SampleRate, Channels, samples);
        }
    }

    [Fact]
    public void Music_goes_down_under_the_voice_and_comes_back()
    {
        var document = VideoDocument.CreateBlank("t", VideoSettings.Default, "V", "Voice");
        var voice = new MediaReference(MediaKind.Audio, "voice");
        var music = new MediaReference(MediaKind.Audio, "music");
        document.Media.Add(voice);
        document.Media.Add(music);
        var musicTrack = new Track(TrackKind.Audio, "Music") { Ducks = true, DuckDecibels = 20 };
        document.Tracks.Add(musicTrack);
        document.Tracks[1].Clips = [new Clip(Guid.NewGuid(), voice.Id, Seconds(0), Seconds(0), Seconds(6))];
        musicTrack.Clips = [new Clip(Guid.NewGuid(), music.Id, Seconds(0), Seconds(0), Seconds(6))];
        // Speech from second 2 to second 4 of the voice file, quiet around it.
        var envelope = new LoudnessEnvelope([.. Enumerable.Range(0, 600).Select(i => i is >= 200 and < 400 ? -20f : -80f)]);

        var timeline = AudioTimeline.From(document, loudnessOf: path => path == "voice" ? envelope : null);
        using var mixer = new AudioMixer(timeline, path => new Constant(path == "music" ? 0.5f : 0f));

        float At(double second) => mixer.Mix((long)(second * AudioFormat.SampleRate), 1).Samples[0];
        Assert.Equal(0.5f, At(1), 3);
        Assert.Equal(0.05f, At(3), 3);
        Assert.InRange(At(1.9), 0.06f, 0.45f);
        Assert.InRange(At(4.3), 0.06f, 0.45f);
        Assert.Equal(0.5f, At(5.5), 3);
    }

    [Fact]
    public void Without_measurements_the_music_is_left_as_it_is()
    {
        var document = VideoDocument.CreateBlank("t", VideoSettings.Default, "V", "A");
        document.Tracks[1].Ducks = true;

        var timeline = AudioTimeline.From(document);

        Assert.Empty(Assert.Single(timeline.Tracks).LowerDuring);
    }
}
