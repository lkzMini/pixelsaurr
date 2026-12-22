using Lienzo.App.ViewModels;
using Lienzo.Core.Timeline;
using Lienzo.Media.Audio;

namespace Lienzo.App.Tests;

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
}
