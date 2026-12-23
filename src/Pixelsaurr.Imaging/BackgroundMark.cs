using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>What decides which part is background.</summary>
public enum BackgroundMethod
{
    /// <summary>The model that knows what things look like.</summary>
    Subject,

    /// <summary>The colours of the edges of the picture.</summary>
    Color,
}

/// <summary>How the background is marked.</summary>
/// <param name="Method">Tolerance and connected area only count for the colours.</param>
/// <param name="Tolerance">How far a colour can be from those of the background.</param>
/// <param name="ConnectedOnly">Only what is reached from the edges of the picture.</param>
/// <param name="Trim">Pixels taken from the edge of what stays.</param>
/// <param name="Softness">Pixels that the edge takes to fade out.</param>
public sealed record BackgroundMarkSettings(BackgroundMethod Method, int Tolerance, bool ConnectedOnly, int Trim, double Softness);

/// <summary>
/// What was added and taken away by hand, to be put over any automatic mark. All of it is kept as the least and the most
/// that each pixel can be marked, so it takes the same however many corrections there are.
/// </summary>
public sealed class BackgroundCorrections
{
    private readonly byte[] _least;
    private readonly byte[] _most;

    private BackgroundCorrections(byte[] least, byte[] most)
    {
        (_least, _most) = (least, most);
    }

    /// <summary>These corrections (null: none yet) and, after them, one more.</summary>
    public static BackgroundCorrections With(BackgroundCorrections? previous, RasterSelection area, SelectionMode mode)
    {
        ArgumentNullException.ThrowIfNull(area);
        var mask = area.Sharp.Mask;
        var (least, most) = (new byte[mask.Length], new byte[mask.Length]);
        Parallel.For(0, area.Height, y =>
        {
            for (var i = y * area.Width; i < (y + 1) * area.Width; i++)
            {
                var (low, high) = previous is null ? ((byte)0, (byte)255) : (previous._least[i], previous._most[i]);
                (least[i], most[i]) = mode switch
                {
                    SelectionMode.Add => (Math.Max(low, mask[i]), Math.Max(high, mask[i])),
                    SelectionMode.Subtract => (Math.Min(low, (byte)(255 - mask[i])), Math.Min(high, (byte)(255 - mask[i]))),
                    SelectionMode.Intersect => (Math.Min(low, mask[i]), Math.Min(high, mask[i])),
                    _ => (mask[i], mask[i]),
                };
            }
        });
        return new BackgroundCorrections(least, most);
    }

    internal byte Apply(int i, byte marked) => Math.Clamp(marked, _least[i], _most[i]);
}

/// <summary>Turns what is known of the background and the corrections by hand into a selection.</summary>
public static class BackgroundMark
{
    /// <summary>A mark of this size at most is made in a few milliseconds, to follow a slider.</summary>
    private const int MostPreviewPixels = 1_500_000;

    /// <summary>For a large picture, how many of its pixels go in each one of a mark that has to be quick.</summary>
    public static int PreviewStep(int width, int height) => BackgroundMap.StepFor(width, height, MostPreviewPixels);

    /// <summary>
    /// The selection, or null when nothing is marked. With a <paramref name="step"/> above 1 it is that many times smaller
    /// than the picture.
    /// </summary>
    /// <param name="subject">How much of each pixel belongs to the subject.</param>
    public static RasterSelection? Build(int width, int height, BackgroundMap? map, byte[]? subject, BackgroundCorrections? corrections, BackgroundMarkSettings settings, int step = 1)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var (columns, rows) = (Math.Max(1, width / step), Math.Max(1, height / step));
        var mask = new byte[columns * rows];
        if (settings.Method == BackgroundMethod.Subject && subject is not null)
        {
            Parallel.For(0, rows, y =>
            {
                for (var x = 0; x < columns; x++)
                {
                    mask[(y * columns) + x] = (byte)(255 - subject[At(x, y)]);
                }
            });
        }
        else if (settings.Method == BackgroundMethod.Color && map is not null)
        {
            var levels = settings.ConnectedOnly ? map.Connected : map.Anywhere;
            Parallel.For(0, rows, y =>
            {
                for (var x = 0; x < columns; x++)
                {
                    mask[(y * columns) + x] = levels[At(x, y)] <= settings.Tolerance ? (byte)255 : (byte)0;
                }
            });
            mask = ColorSelection.Clean(mask, columns);
        }

        if (corrections is not null)
        {
            Parallel.For(0, rows, y =>
            {
                for (var x = 0; x < columns; x++)
                {
                    mask[(y * columns) + x] = corrections.Apply(At(x, y), mask[(y * columns) + x]);
                }
            });
        }

        var trimmed = MaskOps.Grow(mask, columns, (int)Math.Round((double)settings.Trim / step));
        return Selections.Soften(Selections.FromMask(trimmed, columns, rows), settings.Softness / step);

        int At(int x, int y) => (((y * step) + (step / 2)) * width) + (x * step) + (step / 2);
    }
}
