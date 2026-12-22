using Pixelsaurr.App.Services;

namespace Pixelsaurr.App.Tests;

public class DeviceNamesTests
{
    [Theory]
    [InlineData("OpenAL Soft on Microphone (USB Audio)", "Microphone (USB Audio)")]
    [InlineData("Built-in Audio Analog Stereo", "Built-in Audio Analog Stereo")]
    public void The_library_name_is_not_shown(string device, string shown) => Assert.Equal(shown, DeviceNames.Display(device));
}
