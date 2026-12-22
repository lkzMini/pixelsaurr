using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.FFmpeg;

namespace Pixelsaurr.Media.Tests;

public class AudioMixerIntegrationTests(SampleMedia sample) : IClassFixture<SampleMedia>
{
    [Fact]
    public void Mixes_a_real_wav_with_offset_volume_and_fades()
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, FrameRate.Fps30), "V1", "A1");
        var media = new MediaReference(
            MediaKind.Audio,
            sample.AudioPatternPath,
            properties: new MediaProperties(
                MediaTime.FromRational(SampleMedia.AudioPatternFrames, 1, 48000),
                "wav",
                null,
                new AudioStreamProperties("pcm_f32le", 48000, 2)));
        document.Media.Add(media);
        document.Tracks[1].Clips =
        [
            new Clip(Guid.NewGuid(), media.Id, At(1000), At(500), At(2000))
            {
                Volume = 0.5,
                FadeIn = At(100),
                FadeOut = At(100),
            },
        ];
        using var mixer = new AudioMixer(AudioTimeline.From(document), new FFmpegMediaBackend().OpenAudio);

        var block = mixer.Mix(1000, 2000);

        int[] checks = [0, 1, 50, 99, 100, 1000, 1900, 1901, 1999];
        foreach (var i in checks)
        {
            var envelope = 0.5;
            if (i < 100)
            {
                envelope *= i / 100.0;
            }

            var remaining = 2000 - i;
            if (remaining < 100)
            {
                envelope *= remaining / 100.0;
            }

            var expectedLeft = SampleMedia.PatternLeft(500 + i) * envelope;
            var expectedRight = SampleMedia.PatternRight(500 + i) * envelope;
            Assert.Equal(expectedLeft, block.Samples[i * 2], 4);
            Assert.Equal(expectedRight, block.Samples[i * 2 + 1], 4);
        }
    }

    private static MediaTime At(long samples) => MediaTime.FromRational(samples, 1, AudioFormat.SampleRate);
}
