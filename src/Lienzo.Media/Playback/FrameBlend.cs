using Lienzo.Core.Timeline;

namespace Lienzo.Media.Playback;

/// <summary>
/// Mixes BGRA preview frames for transitions. Sources can differ in shape, so each is first centred on a black canvas of
/// the preview's size.
/// </summary>
public static class FrameBlend
{
    public static VideoFrame Dissolve(VideoFrame from, VideoFrame to, double mix, int width, int height, MediaTime time)
    {
        var first = OnCanvas(from, width, height);
        var second = OnCanvas(to, width, height);
        var weight = (int)Math.Round(Math.Clamp(mix, 0, 1) * 256);
        for (var i = 0; i < first.Length; i++)
        {
            first[i] = (byte)((first[i] * (256 - weight) + second[i] * weight) >> 8);
        }

        return new VideoFrame(width, height, width * 4, first, time);
    }

    /// <param name="amount">0 = the picture, 1 = only the colour.</param>
    public static VideoFrame Fade(VideoFrame frame, bool toWhite, double amount, int width, int height, MediaTime time)
    {
        var pixels = OnCanvas(frame, width, height);
        var weight = (int)Math.Round(Math.Clamp(amount, 0, 1) * 256);
        var target = (toWhite ? 255 : 0) * weight;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)((pixels[i] * (256 - weight) + target) >> 8);
            pixels[i + 1] = (byte)((pixels[i + 1] * (256 - weight) + target) >> 8);
            pixels[i + 2] = (byte)((pixels[i + 2] * (256 - weight) + target) >> 8);
        }

        return new VideoFrame(width, height, width * 4, pixels, time);
    }

    /// <summary>A new opaque buffer with the frame scaled to fit and centred (nearest pixel: it is a preview).</summary>
    private static byte[] OnCanvas(VideoFrame frame, int width, int height)
    {
        var canvas = new byte[width * height * 4];
        for (var i = 3; i < canvas.Length; i += 4)
        {
            canvas[i] = 255;
        }

        var scale = Math.Min((double)width / frame.Width, (double)height / frame.Height);
        var drawnWidth = Math.Clamp((int)Math.Round(frame.Width * scale), 1, width);
        var drawnHeight = Math.Clamp((int)Math.Round(frame.Height * scale), 1, height);
        var left = (width - drawnWidth) / 2;
        var top = (height - drawnHeight) / 2;
        for (var y = 0; y < drawnHeight; y++)
        {
            var source = y * frame.Height / drawnHeight * frame.Stride;
            var target = ((top + y) * width + left) * 4;
            if (drawnWidth == frame.Width)
            {
                Buffer.BlockCopy(frame.Pixels, source, canvas, target, drawnWidth * 4);
                continue;
            }

            for (var x = 0; x < drawnWidth; x++)
            {
                Buffer.BlockCopy(frame.Pixels, source + x * frame.Width / drawnWidth * 4, canvas, target + x * 4, 4);
            }
        }

        return canvas;
    }
}
