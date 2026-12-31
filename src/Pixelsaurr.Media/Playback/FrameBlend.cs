using System.Runtime.InteropServices;
using Pixelsaurr.Core.Timeline;
using SkiaSharp;

namespace Pixelsaurr.Media.Playback;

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

    /// <summary>The frame scaled smoothly to fill the box, keeping its shape.</summary>
    public static VideoFrame Fit(VideoFrame frame, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (Fills(frame, width, height))
        {
            return frame;
        }

        var scale = Math.Min((double)width / frame.Width, (double)height / frame.Height);
        var info = new SKImageInfo(
            Math.Clamp((int)Math.Round(frame.Width * scale), 1, width), Math.Clamp((int)Math.Round(frame.Height * scale), 1, height),
            SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pixels = new byte[info.BytesSize];
        var from = GCHandle.Alloc(frame.Pixels, GCHandleType.Pinned);
        var to = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var source = new SKPixmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), from.AddrOfPinnedObject(), frame.Stride);
            using var target = new SKPixmap(info, to.AddrOfPinnedObject(), info.RowBytes);
            source.ScalePixels(target, scale > 1 ? new SKSamplingOptions(SKCubicResampler.Mitchell) : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        finally
        {
            from.Free();
            to.Free();
        }

        return new VideoFrame(info.Width, info.Height, info.RowBytes, pixels, frame.Timestamp);
    }

    /// <summary>The frame touches two sides of the box, give or take the pixel lost to keeping sizes even.</summary>
    private static bool Fills(VideoFrame frame, int width, int height) =>
        frame.Width <= width && frame.Height <= height && (width - frame.Width < 2 || height - frame.Height < 2);

    /// <summary>A new opaque black buffer of the given size.</summary>
    internal static byte[] Black(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
        }

        return pixels;
    }

    /// <summary>A new opaque buffer with the frame centred, scaled to fit when it does not already (nearest pixel: it is a preview).</summary>
    internal static byte[] OnCanvas(VideoFrame frame, int width, int height)
    {
        if (frame.Width == width && frame.Height == height && frame.Stride == width * 4)
        {
            return frame.Pixels.AsSpan(0, width * height * 4).ToArray();
        }

        var canvas = new byte[width * height * 4];
        for (var i = 3; i < canvas.Length; i += 4)
        {
            canvas[i] = 255;
        }

        var scale = Fills(frame, width, height) ? 1 : Math.Min((double)width / frame.Width, (double)height / frame.Height);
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
