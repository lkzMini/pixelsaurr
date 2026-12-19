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
}
