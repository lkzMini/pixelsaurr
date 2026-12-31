using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.Media.Tests;

public sealed class ColorTests
{
    private static VideoFrame Pixel(byte b, byte g, byte r) => new(1, 1, 4, [b, g, r, 255], MediaTime.Zero);

    [Fact]
    public void Light_and_color_change_a_copy_of_the_frame()
    {
        var frame = Pixel(40, 100, 200);

        var brighter = FrameColor.Apply(frame, new ClipColor { Brightness = 50 });
        var gray = FrameColor.Apply(frame, new ClipColor { Saturation = -100 });
        var warm = FrameColor.Apply(frame, new ClipColor { Warmth = 100 });
        var flat = FrameColor.Apply(frame, new ClipColor { Contrast = -100 });

        Assert.Equal(new byte[] { 104, 164, 255, 255 }, brighter.Pixels);
        Assert.Equal(gray.Pixels[0], gray.Pixels[1]);
        Assert.Equal(gray.Pixels[1], gray.Pixels[2]);
        Assert.Equal(new byte[] { 0, 100, 240, 255 }, warm.Pixels);
        Assert.Equal(new byte[] { 128, 128, 128, 255 }, flat.Pixels);
        Assert.Equal(new byte[] { 40, 100, 200, 255 }, frame.Pixels);
    }
}
