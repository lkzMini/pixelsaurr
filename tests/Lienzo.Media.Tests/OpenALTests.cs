using Lienzo.Media.Audio;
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
}
