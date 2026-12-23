using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>A brush stroke that hides part of a layer, or brings it back.</summary>
public sealed class MaskStroke(LayerMask mask, RasterSelection? selection, bool hides, double opacity) : BrushStroke(mask.Width, mask.Height)
{
    private readonly long _version = mask.Version;
    private readonly byte[] _before = (byte[])mask.Coverage.Clone();
    private readonly byte _value = hides ? (byte)0 : (byte)255;
    private readonly int _opacity = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);

    protected override void Apply(PixelRect rect)
    {
        for (var y = rect.Y; y < rect.Bottom; y++)
        {
            for (var i = (y * mask.Width) + rect.X; i < (y * mask.Width) + rect.Right; i++)
            {
                var m = Coverage[i] * _opacity;
                if (selection is not null)
                {
                    m = m * selection.Mask[i] / 255;
                }

                mask.Coverage[i] = PixelMath.Mix(_before[i], _value, (m + 127) / 255);
            }
        }

        Touched = Touched.Union(rect);
    }

    /// <summary>The undo step; null if nothing was painted.</summary>
    public MaskEditCommand? Finish(RasterDocument document, RasterItem layer, string description) => Touched.IsEmpty
        ? null
        : new MaskEditCommand(document, layer, mask, Touched, MaskEditCommand.Read(new LayerMask(mask.Width, mask.Height, _before), Touched), _version, description);
}
