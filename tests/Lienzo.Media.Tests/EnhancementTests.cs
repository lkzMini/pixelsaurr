using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;
using Lienzo.Media.Audio;
using Lienzo.Media.Audio.Enhancement;

namespace Lienzo.Media.Tests;

/// <summary>The effects on synthetic sound: a tone that stands for speech, over hiss.</summary>
public class EnhancementTests
{
    private const int Rate = AudioFormat.SampleRate;

    /// <summary>One second of hiss, then one of hiss and tone, repeated.</summary>
    private static float[] Speech(float tone = 0.1f, float hiss = 0.01f, int seconds = 4)
    {
        var random = new Random(1);
        var samples = new float[seconds * Rate * 2];
        for (var i = 0; i < seconds * Rate; i++)
        {
            var value = ((float)random.NextDouble() * 2 - 1) * hiss;
            if (i / Rate % 2 == 1)
            {
                value += tone * (float)Math.Sin(2 * Math.PI * 440 * i / Rate);
            }

            samples[2 * i] = samples[2 * i + 1] = value;
        }

        return samples;
    }

    private static double Level(float[] stereo, double fromSecond, double toSecond)
    {
        var sum = 0.0;
        var from = (int)(fromSecond * Rate);
        var to = (int)(toSecond * Rate);
        for (var i = from; i < to; i++)
        {
            sum += stereo[2 * i] * stereo[2 * i];
        }

        return 10 * Math.Log10(sum / (to - from) + 1e-20);
    }

    private static float[] Run(float[] source, AudioEnhancement settings, int from = 0, int frames = -1)
    {
        var profile = AudioProfile.Analyze(() => new MemoryDecoder(source), TestContext.Current.CancellationToken);
        using var decoder = new ProcessedAudioDecoder(new MemoryDecoder(source)) { Processing = new AudioProcessing(settings, profile) };
        frames = frames < 0 ? source.Length / 2 - from : frames;
        var output = new List<float>();
        var position = from;
        while (output.Count < frames * 2
            && decoder.ReadAt(MediaTime.FromRational(position, 1, Rate), TestContext.Current.CancellationToken) is { } block)
        {
            output.AddRange(block.Samples);
            position += block.FrameCount;
        }

        return [.. output.Take(frames * 2)];
    }

    [Fact]
    public void The_profile_tells_speech_from_background_noise()
    {
        var profile = AudioProfile.Analyze(() => new MemoryDecoder(Speech()), TestContext.Current.CancellationToken);

        Assert.InRange(profile.SpeechDecibels, -25, -21);
        Assert.True(profile.HasNoise);
    }

    [Fact]
    public void Noise_reduction_quiets_the_pauses_and_keeps_the_voice_and_its_timing()
    {
        var source = Speech();

        var output = Run(source, new AudioEnhancement { ReducesNoise = true, NoiseAmount = 1 });

        Assert.Equal(source.Length, output.Length);
        Assert.True(Level(output, 2.2, 2.8) < Level(source, 2.2, 2.8) - 10);
        Assert.InRange(Level(output, 1.2, 1.8) - Level(source, 1.2, 1.8), -1.5, 0.5);
        Assert.True(Level(output, 0.98, 0.999) < -40);
        Assert.True(Level(output, 1.01, 1.03) > -30);
    }

    [Fact]
    public void With_no_effect_that_changes_it_the_sound_comes_out_as_it_went_in()
    {
        var source = Speech();

        var output = Run(source, new AudioEnhancement { Equalizes = true });

        for (var i = 0; i < source.Length; i += 997)
        {
            Assert.Equal(source[i], output[i], 0.001f);
        }
    }

    [Fact]
    public void A_quiet_voice_is_brought_to_the_target_and_a_loud_one_never_clips()
    {
        var quiet = Run(Speech(tone: 0.02f, hiss: 0.0005f), new AudioEnhancement { Normalizes = true, TargetDecibels = -16 });
        var loud = Run(Speech(tone: 0.99f), new AudioEnhancement { Equalizes = true, Bass = 12, Mid = 12, Treble = 12 });

        Assert.InRange(Level(quiet, 1.2, 1.8), -17.5, -14.5);
        Assert.All(loud, sample => Assert.InRange(sample, -1f, 1f));
    }

    [Fact]
    public void Compression_narrows_the_difference_between_loud_and_soft()
    {
        var source = Speech(hiss: 0);
        for (var i = 3 * Rate * 2; i < source.Length; i++)
        {
            source[i] *= 4;
        }

        var output = Run(source, new AudioEnhancement { Compresses = true, CompressionAmount = 1 });

        var before = Level(source, 3.3, 3.8) - Level(source, 1.3, 1.8);
        var after = Level(output, 3.3, 3.8) - Level(output, 1.3, 1.8);
        Assert.True(after < before - 4, $"{before:0.0} dB became {after:0.0} dB");
    }

    [Fact]
    public void Starting_in_the_middle_sounds_like_playing_through()
    {
        var source = Speech();
        var settings = AudioEnhancement.Voice;

        var whole = Run(source, settings);
        var part = Run(source, settings, from: 3 * Rate / 2, frames: Rate / 4);

        for (var i = 0; i < part.Length; i += 101)
        {
            Assert.Equal(whole[3 * Rate / 2 * 2 + i], part[i], 0.02f);
        }
    }

    [Fact]
    public void The_timeline_carries_the_effects_of_each_track_except_the_one_being_compared()
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, FrameRate.Fps30), "V1", "A1");
        var media = new MediaReference(MediaKind.Audio, "/voice.wav");
        document.Media.Add(media);
        var track = document.Tracks[1];
        track.Clips = [new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.Zero, MediaTime.FromSeconds(1))];
        track.Enhancement = AudioEnhancement.Voice;
        var profile = new AudioProfile(-20, new float[513]);

        var waiting = AudioTimeline.From(document);
        var enhanced = AudioTimeline.From(document, profileOf: _ => profile);
        var compared = AudioTimeline.From(document, profileOf: _ => profile, originalTrack: track.Id);

        Assert.Null(waiting.Tracks[0].Clips[0].Processing);
        Assert.Equal(AudioEnhancement.Voice, enhanced.Tracks[0].Clips[0].Processing!.Settings);
        Assert.Null(compared.Tracks[0].Clips[0].Processing);
        Assert.True(waiting.HasSameLayout(enhanced));
    }

    private sealed class MemoryDecoder(float[] samples) : IAudioDecoder
    {
        private long _next;

        public AudioStreamInfo Stream { get; } = new(0, "memory", Rate, 2, MediaTime.FromRational(samples.Length / 2, 1, Rate));

        public int SampleRate => Rate;

        public int Channels => 2;

        public AudioBlock? ReadNext(CancellationToken cancellationToken = default) =>
            ReadAt(MediaTime.FromRational(_next, 1, Rate), cancellationToken);

        public AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default)
        {
            var start = position.ToRational(1, Rate);
            var frames = (int)Math.Min(1500, samples.Length / 2 - start);
            if (frames <= 0)
            {
                return null;
            }

            _next = start + frames;
            return new AudioBlock(position, Rate, 2, samples.AsSpan((int)start * 2, frames * 2).ToArray());
        }

        public void Dispose()
        {
        }
    }
}
