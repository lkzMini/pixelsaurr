using Pixelsaurr.App.ViewModels;

namespace Pixelsaurr.App.Tests;

public sealed class MicrophoneMeterTests
{
    [Fact]
    public void A_pause_between_words_does_not_read_as_silence()
    {
        var meter = new MicrophoneMeter();
        var verdicts = new HashSet<MicrophoneLevel>();

        // Half a second of voice, then a second of pause, for a minute.
        for (var tick = 0; tick < 30 * 60; tick++)
        {
            meter.Add(tick % MicrophoneMeter.WindowTicks < 15 ? 0.3 : 0, clipped: false);
            verdicts.Add(meter.Level);
        }

        Assert.Equal([MicrophoneLevel.Good], verdicts);
    }

    [Fact]
    public void A_loud_word_is_forgotten_after_the_window()
    {
        var meter = new MicrophoneMeter();
        meter.Add(1, clipped: true);
        Assert.Equal(MicrophoneLevel.TooLoud, meter.Level);
        Assert.True(meter.Clipped);

        for (var tick = 0; tick < MicrophoneMeter.WindowTicks; tick++)
        {
            meter.Add(0.01, clipped: false);
        }

        Assert.Equal(MicrophoneLevel.Low, meter.Level);
        Assert.False(meter.Clipped);
    }

    [Fact]
    public void Without_sound_it_says_silent_and_the_bar_falls_gradually()
    {
        var meter = new MicrophoneMeter();
        meter.Add(1, clipped: false);
        Assert.Equal(1, meter.Bar, 3);
        meter.Add(0, clipped: false);
        Assert.InRange(meter.Bar, 0.5, 0.99);

        for (var tick = 0; tick < MicrophoneMeter.WindowTicks; tick++)
        {
            meter.Add(0, clipped: false);
        }

        Assert.Equal(MicrophoneLevel.Silent, meter.Level);
        Assert.InRange(meter.Bar, 0, 0.01);
    }
}
