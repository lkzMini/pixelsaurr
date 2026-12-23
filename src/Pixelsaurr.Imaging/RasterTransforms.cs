using System.Runtime.InteropServices;
using ImageMagick;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

public enum ResampleMethod
{
    Nearest,
    Bilinear,
    Bicubic,
    Lanczos,
}

public enum RotateAngle
{
    Clockwise90,
    CounterClockwise90,
    Half,
}

/// <summary>Whole-buffer geometric operations. All return new buffers; the input is never modified.</summary>
public static class RasterTransforms
{
    public static PixelBuffer Rotate(PixelBuffer source, RotateAngle angle)
    {
        ArgumentNullException.ThrowIfNull(source);
        var (w, h) = (source.Width, source.Height);
        var input = MemoryMarshal.Cast<byte, uint>(source.Pixels.AsSpan());
        var painted = source.Painted;
        var result = angle == RotateAngle.Half ? PixelBuffer.Empty(w, h) : PixelBuffer.Empty(h, w);
        var output = MemoryMarshal.Cast<byte, uint>(result.Pixels.AsSpan());
        switch (angle)
        {
            case RotateAngle.Half:
                for (var y = painted.Y; y < painted.Bottom; y++)
                {
                    var row = output.Slice(((h - 1 - y) * w) + w - painted.Right, painted.Width);
                    input.Slice((y * w) + painted.X, painted.Width).CopyTo(row);
                    row.Reverse();
                }

                result.MarkPainted(new PixelRect(w - painted.Right, h - painted.Bottom, painted.Width, painted.Height));
                break;
            case RotateAngle.Clockwise90:
                for (var y = painted.Y; y < painted.Bottom; y++)
                {
                    for (var x = painted.X; x < painted.Right; x++)
                    {
                        output[(x * h) + (h - 1 - y)] = input[(y * w) + x];
                    }
                }

                result.MarkPainted(new PixelRect(h - painted.Bottom, painted.X, painted.Height, painted.Width));
                break;
            case RotateAngle.CounterClockwise90:
                for (var y = painted.Y; y < painted.Bottom; y++)
                {
                    for (var x = painted.X; x < painted.Right; x++)
                    {
                        output[((w - 1 - x) * h) + y] = input[(y * w) + x];
                    }
                }

                result.MarkPainted(new PixelRect(painted.Y, w - painted.Right, painted.Height, painted.Width));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(angle), angle, null);
        }

        return result;
    }

    public static PixelBuffer FlipHorizontal(PixelBuffer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var painted = source.Painted;
        var result = PixelBuffer.Empty(source.Width, source.Height);
        var input = MemoryMarshal.Cast<byte, uint>(source.Pixels.AsSpan());
        var output = MemoryMarshal.Cast<byte, uint>(result.Pixels.AsSpan());
        for (var y = painted.Y; y < painted.Bottom; y++)
        {
            var row = output.Slice(((y + 1) * source.Width) - painted.Right, painted.Width);
            input.Slice((y * source.Width) + painted.X, painted.Width).CopyTo(row);
            row.Reverse();
        }

        result.MarkPainted(painted with { X = source.Width - painted.Right });
        return result;
    }

    public static PixelBuffer FlipVertical(PixelBuffer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var painted = source.Painted;
        var result = PixelBuffer.Empty(source.Width, source.Height);
        for (var y = painted.Y; y < painted.Bottom; y++)
        {
            PixelCopy.Copy(source, painted with { Y = y, Height = 1 }, result, painted.X, source.Height - 1 - y);
        }

        result.MarkPainted(painted with { Y = source.Height - painted.Bottom });
        return result;
    }

    /// <summary>
    /// Places <paramref name="source"/> at (<paramref name="offsetX"/>, <paramref name="offsetY"/>) on a new canvas;
    /// used for canvas size (positive offsets grow) and crop (negative offsets). Uncovered pixels are transparent
    /// or <paramref name="fill"/> (premultiplied BGRA as a little-endian uint).
    /// </summary>
    public static PixelBuffer Reframe(PixelBuffer source, int width, int height, int offsetX, int offsetY, uint? fill = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var result = PixelBuffer.Empty(width, height);
        if (fill is { } color)
        {
            result.MarkPainted(new PixelRect(0, 0, width, height));
            MemoryMarshal.Cast<byte, uint>(result.Pixels.AsSpan()).Fill(color);
        }

        var painted = source.Painted;
        var target = (painted with { X = painted.X + offsetX, Y = painted.Y + offsetY }).Intersect(new PixelRect(0, 0, width, height));
        if (!target.IsEmpty)
        {
            PixelCopy.Copy(source, target with { X = target.X - offsetX, Y = target.Y - offsetY }, result, target.X, target.Y);
            result.MarkPainted(target);
        }

        return result;
    }

    public static PixelBuffer Resize(PixelBuffer source, int width, int height, ResampleMethod method, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (width == source.Width && height == source.Height)
        {
            return source.Clone();
        }

        var straight = (byte[])source.Pixels.Clone();
        PixelMath.Unpremultiply(straight);
        using var image = new MagickImage(straight, new PixelReadSettings((uint)source.Width, (uint)source.Height, StorageType.Char, PixelMapping.BGRA));
        image.Progress += (_, e) => e.Cancel = cancellationToken.IsCancellationRequested;
        image.FilterType = method switch
        {
            ResampleMethod.Nearest => FilterType.Point,
            ResampleMethod.Bilinear => FilterType.Triangle,
            ResampleMethod.Bicubic => FilterType.Catrom,
            ResampleMethod.Lanczos => FilterType.Lanczos,
            _ => throw new ArgumentOutOfRangeException(nameof(method), method, null),
        };
        try
        {
            image.Resize(new MagickGeometry((uint)width, (uint)height) { IgnoreAspectRatio = true });
        }
        catch (MagickException) when (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        cancellationToken.ThrowIfCancellationRequested();
        return ImageImporter.ToBuffer(image);
    }

    /// <summary>Applies the EXIF orientation reported by the decoder, so the image is stored upright.</summary>
    public static PixelBuffer ApplyOrigin(PixelBuffer source, SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => FlipHorizontal(source),
        SKEncodedOrigin.BottomRight => Rotate(source, RotateAngle.Half),
        SKEncodedOrigin.BottomLeft => FlipVertical(source),
        SKEncodedOrigin.LeftTop => Rotate(FlipHorizontal(source), RotateAngle.CounterClockwise90),
        SKEncodedOrigin.RightTop => Rotate(source, RotateAngle.Clockwise90),
        SKEncodedOrigin.RightBottom => Rotate(FlipHorizontal(source), RotateAngle.Clockwise90),
        SKEncodedOrigin.LeftBottom => Rotate(source, RotateAngle.CounterClockwise90),
        _ => source,
    };
}
