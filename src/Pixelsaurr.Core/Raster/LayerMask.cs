using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Raster;

/// <summary>
/// What a layer or folder hides without erasing it: one byte per pixel, 0 = hidden, 255 = shown. Strokes change it in place and
/// tell the document, like those on the pixels.
/// </summary>
public sealed class LayerMask
{
    public LayerMask(int width, int height, byte[] coverage)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        if (coverage.Length != width * height)
        {
            throw new ArgumentException("Mask size does not match.", nameof(coverage));
        }

        Width = width;
        Height = height;
        Coverage = coverage;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Coverage { get; }

    /// <summary>What it says of anything beyond its edges, when a folder moves: 255 is shown.</summary>
    public byte Around { get; init; } = 255;

    /// <summary>Identifies what the mask is now; see <see cref="ContentVersion"/>.</summary>
    public long Version { get; internal set; } = ContentVersion.Next();

    public static LayerMask Filled(int width, int height, byte value)
    {
        var coverage = new byte[width * height];
        coverage.AsSpan().Fill(value);
        return new LayerMask(width, height, coverage);
    }

    /// <summary>The same, but hiding also what <paramref name="selection"/> has inside.</summary>
    public static LayerMask Hiding(LayerMask? mask, RasterSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var coverage = new byte[selection.Mask.Length];
        for (var i = 0; i < coverage.Length; i++)
        {
            coverage[i] = (byte)((((mask?.Coverage[i] ?? 255) * (255 - selection.Mask[i])) + 127) / 255);
        }

        return new LayerMask(selection.Width, selection.Height, coverage) { Around = mask?.Around ?? 255 };
    }

    /// <summary>The same, but hiding also everything outside <paramref name="rect"/>.</summary>
    /// <param name="around">What it says from then on of what is beyond its edges.</param>
    public static LayerMask Keeping(LayerMask? mask, int width, int height, PixelRect rect, byte around)
    {
        var coverage = new byte[width * height];
        var kept = rect.Intersect(new PixelRect(0, 0, width, height));
        for (var y = kept.Y; y < kept.Bottom; y++)
        {
            var row = coverage.AsSpan((y * width) + kept.X, kept.Width);
            if (mask is null)
            {
                row.Fill(255);
            }
            else
            {
                mask.Coverage.AsSpan((y * width) + kept.X, kept.Width).CopyTo(row);
            }
        }

        return new LayerMask(width, height, coverage) { Around = around };
    }

    public LayerMask Clone() => new(Width, Height, (byte[])Coverage.Clone()) { Around = Around, Version = Version };

    /// <summary>The mask as an opaque grey picture, to save it or to resize and turn it like any other.</summary>
    public PixelBuffer ToPixels()
    {
        var pixels = new PixelBuffer(Width, Height);
        for (var i = 0; i < Coverage.Length; i++)
        {
            pixels.Pixels.AsSpan(i * 4, 3).Fill(Coverage[i]);
            pixels.Pixels[(i * 4) + 3] = 255;
        }

        return pixels;
    }

    public static LayerMask FromPixels(PixelBuffer pixels, byte around = 255)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        var coverage = new byte[pixels.Width * pixels.Height];
        for (var i = 0; i < coverage.Length; i++)
        {
            coverage[i] = pixels.Pixels[i * 4];
        }

        return new LayerMask(pixels.Width, pixels.Height, coverage) { Around = around };
    }
}

/// <summary>Undo step for giving a layer or folder another mask, or none.</summary>
public sealed class SetMaskCommand(RasterItem layer, LayerMask? after, string description) : IUndoableCommand
{
    private readonly LayerMask? _before = layer.Mask;

    public string Description => description;

    public long EstimatedBytes => (_before?.Coverage.LongLength ?? 0) + (after?.Coverage.LongLength ?? 0);

    public void Execute() => layer.Mask = after;

    public void Undo() => layer.Mask = _before;
}

/// <summary>Undo step for a stroke on the mask, already done, given what was inside <paramref name="rect"/> before it.</summary>
/// <param name="version">The <see cref="LayerMask.Version"/> from before the stroke.</param>
public sealed class MaskEditCommand(RasterDocument document, RasterItem layer, LayerMask mask, PixelRect rect, byte[] before, long version, string description) : IUndoableCommand
{
    private readonly byte[] _after = Read(mask, rect);
    private readonly long _versionAfter = mask.Version;

    public string Description => description;

    public long EstimatedBytes => before.LongLength + _after.LongLength;

    public void Execute() => Write(_after, _versionAfter);

    public void Undo() => Write(before, version);

    public static byte[] Read(LayerMask mask, PixelRect rect)
    {
        var data = new byte[rect.Width * rect.Height];
        for (var y = 0; y < rect.Height; y++)
        {
            mask.Coverage.AsSpan(((rect.Y + y) * mask.Width) + rect.X, rect.Width).CopyTo(data.AsSpan(y * rect.Width));
        }

        return data;
    }

    private void Write(byte[] data, long contentVersion)
    {
        for (var y = 0; y < rect.Height; y++)
        {
            data.AsSpan(y * rect.Width, rect.Width).CopyTo(mask.Coverage.AsSpan(((rect.Y + y) * mask.Width) + rect.X));
        }

        document.NotifyMaskChanged(layer, rect, contentVersion);
    }
}
