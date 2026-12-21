using Lienzo.Media.Audio;
using Lienzo.Media.Playback;
using Silk.NET.OpenAL;

namespace Lienzo.Media.Tests;

public class OpenALTests
{
    [Fact]
    public unsafe void Default_playback_device_opens()
    {
        using var alc = ALContext.GetApi(soft: false);

        var device = alc.OpenDevice(null);
        try
        {
            Assert.True(device != null, "OpenAL could not open the default output device.");
        }
        finally
        {
            if (device != null)
            {
                alc.CloseDevice(device);
            }
        }
    }

    [Fact]
    public void Lists_output_and_input_devices()
    {
        var outputs = AudioDevices.ListOutputDevices();
        var inputs = AudioDevices.ListInputDevices();

        Assert.True(AudioDevices.IsAvailable);
        Assert.NotEmpty(outputs.Devices);
        Assert.NotEmpty(inputs.Devices);
        Assert.Contains(outputs.DefaultDevice, outputs.Devices);
    }

    [Fact]
    public void Output_plays_silent_buffers_stops_and_can_queue_again()
    {
        using var output = OpenAlAudioOutput.Open(null, AudioPlaybackClock.BufferFrames, AudioPlaybackClock.BufferCount);
        var silence = new float[AudioPlaybackClock.BufferFrames * AudioFormat.Channels];
        for (var i = 0; i < AudioPlaybackClock.BufferCount; i++)
        {
            output.Queue(silence);
        }

        output.Play();

        var deadline = Environment.TickCount64 + 2000;
        while (output.SampleOffset == 0 && output.ProcessedBuffers == 0 && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(5);
        }

        Assert.True(output.SampleOffset > 0 || output.ProcessedBuffers > 0, "the source did not advance");
        output.StopAndClear();
        for (var i = 0; i < AudioPlaybackClock.BufferCount; i++)
        {
            output.Queue(silence);
        }

        output.Play();
        Assert.True(output.IsPlaying);
        output.StopAndClear();
    }
}
