using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Media.Playback;

/// <summary>Changes the light and color of a BGRA frame. The frame given is left as it is, since it may be cached.</summary>
public static class FrameColor
{
    public static VideoFrame Apply(VideoFrame frame, ClipColor color)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(color);
        var contrast = 1 + color.Contrast / 100;
        var light = color.Brightness / 100 * 128;
        var warmth = color.Warmth / 100 * 40;
        var blue = Table(contrast, light - warmth);
        var green = Table(contrast, light);
        var red = Table(contrast, light + warmth);
        var saturation = (int)Math.Round((1 + color.Saturation / 100) * 256);
        var pixels = new byte[frame.Stride * frame.Height];
        Parallel.For(0, frame.Height, y =>
        {
            var at = y * frame.Stride;
            for (var x = 0; x < frame.Width; x++, at += 4)
            {
                int b = blue[frame.Pixels[at]], g = green[frame.Pixels[at + 1]], r = red[frame.Pixels[at + 2]];
                if (saturation != 256)
                {
                    var gray = (19 * b + 183 * g + 54 * r) >> 8;
                    b = Math.Clamp(gray + (((b - gray) * saturation) >> 8), 0, 255);
                    g = Math.Clamp(gray + (((g - gray) * saturation) >> 8), 0, 255);
                    r = Math.Clamp(gray + (((r - gray) * saturation) >> 8), 0, 255);
                }

                pixels[at] = (byte)b;
                pixels[at + 1] = (byte)g;
                pixels[at + 2] = (byte)r;
                pixels[at + 3] = frame.Pixels[at + 3];
            }
        });
        return new VideoFrame(frame.Width, frame.Height, frame.Stride, pixels, frame.Timestamp);
    }

    private static byte[] Table(double contrast, double offset)
    {
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            table[i] = (byte)Math.Clamp(Math.Round((i - 128) * contrast + 128 + offset), 0, 255);
        }

        return table;
    }
}
