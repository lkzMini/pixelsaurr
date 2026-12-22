using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.App.Tests;

public class ClipSoundTests
{
    private static readonly MediaTime Length = new(MediaTime.TicksPerSecond);

    private static Distortion Heard(float peak, double volume)
    {
        var waveform = new Waveform("memory", Length, 1, [-peak], [peak]);
        var clip = new AudioClip(Guid.NewGuid(), "memory", MediaTime.Zero, MediaTime.Zero, Length, volume, MediaTime.Zero, MediaTime.Zero);
        var sound = new ClipSound(waveform, null, clip, rowVolume: 1, isSilenced: false, hearsOriginal: false);
        return sound.Heard(MediaTime.Zero, MediaTime.Zero).Distortion;
    }

    [Theory]
    [InlineData(0.5f, 1, Distortion.None)]
    [InlineData(0.5f, 2.5, Distortion.TooLoud)]
    [InlineData(1f, 1, Distortion.InTheRecording)]
    [InlineData(1f, 0.5, Distortion.InTheRecording)]
    [InlineData(1f, 2, Distortion.TooLoud)]
    public void Distortion_tells_a_clipped_recording_from_too_much_volume(float peak, double volume, Distortion expected) =>
        Assert.Equal(expected, Heard(peak, volume));

    [Theory]
    [InlineData(1700, 1, 0, Distortion.TooLoud)]
    [InlineData(1700, 0.5, 0, Distortion.None)]
    [InlineData(1700, 1, 40, Distortion.None)]
    [InlineData(100, 1, 0, Distortion.None)]
    public void The_worst_of_a_clip_is_found_wherever_it_is_and_only_inside_it(int loudBucket, double volume, double fadeOutSeconds, Distortion expected)
    {
        // A minute of soft sound with one loud moment, used from the tenth second on.
        var max = Enumerable.Repeat(0.1f, 60 * Waveform.BucketsPerSecond).ToArray();
        max[loudBucket] = 0.995f;
        var waveform = new Waveform("memory", MediaTime.FromSeconds(60), max.Length, new float[max.Length], max);
        var clip = new AudioClip(
            Guid.NewGuid(), "memory", MediaTime.FromSeconds(5), MediaTime.FromSeconds(10), MediaTime.FromSeconds(50), volume,
            MediaTime.Zero, MediaTime.FromSeconds(fadeOutSeconds));

        Assert.Equal(expected, new ClipSound(waveform, null, clip, rowVolume: 1, isSilenced: false, hearsOriginal: false).Worst());
    }
}
