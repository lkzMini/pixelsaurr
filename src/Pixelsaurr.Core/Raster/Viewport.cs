namespace Pixelsaurr.Core.Raster;

/// <summary>Zoom and pan of an image inside a view: screen = image × Zoom + Offset.</summary>
public sealed class Viewport
{
    public const double MinZoom = 0.01;
    public const double MaxZoom = 64;

    private static readonly double[] Steps =
        [0.01, 0.02, 0.03, 0.05, 0.0625, 0.0833, 0.125, 0.1667, 0.25, 0.3333, 0.5, 0.6667, 1, 1.5, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 64];

    public double Zoom { get; private set; } = 1;

    public double OffsetX { get; private set; }

    public double OffsetY { get; private set; }

    public event EventHandler? Changed;

    /// <summary>False until the first <see cref="Set"/> (the view fits the image on first show).</summary>
    public bool IsPlaced { get; private set; }

    public (double X, double Y) ToImage(double screenX, double screenY) => ((screenX - OffsetX) / Zoom, (screenY - OffsetY) / Zoom);

    public (double X, double Y) ToScreen(double imageX, double imageY) => ((imageX * Zoom) + OffsetX, (imageY * Zoom) + OffsetY);

    /// <summary>Image pixels visible in a view of the given size.</summary>
    public PixelRect VisibleImageRect(double viewWidth, double viewHeight)
    {
        var (left, top) = ToImage(0, 0);
        var (right, bottom) = ToImage(viewWidth, viewHeight);
        return PixelRect.Enclosing(left, top, right, bottom);
    }

    public void Set(double zoom, double offsetX, double offsetY)
    {
        Zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        OffsetX = offsetX;
        OffsetY = offsetY;
        IsPlaced = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void PanBy(double dx, double dy) => Set(Zoom, OffsetX + dx, OffsetY + dy);

    /// <summary>Zooms keeping the image point under (<paramref name="screenX"/>, <paramref name="screenY"/>) fixed.</summary>
    public void ZoomAt(double zoom, double screenX, double screenY)
    {
        var (ix, iy) = ToImage(screenX, screenY);
        var z = Math.Clamp(zoom, MinZoom, MaxZoom);
        Set(z, screenX - (ix * z), screenY - (iy * z));
    }

    public static double NextStep(double zoom) => Steps.FirstOrDefault(s => s > zoom * 1.001, MaxZoom);

    public static double PreviousStep(double zoom) => Steps.LastOrDefault(s => s < zoom / 1.001, MinZoom);

    /// <summary>Largest zoom (at most 100 %) that shows the whole image with a margin, centered.</summary>
    public void Fit(double viewWidth, double viewHeight, int imageWidth, int imageHeight, double margin = 24)
    {
        var available = (Width: Math.Max(1, viewWidth - (2 * margin)), Height: Math.Max(1, viewHeight - (2 * margin)));
        var zoom = Math.Min(1, Math.Min(available.Width / imageWidth, available.Height / imageHeight));
        Center(Math.Clamp(zoom, MinZoom, MaxZoom), viewWidth, viewHeight, imageWidth, imageHeight);
    }

    public void Center(double zoom, double viewWidth, double viewHeight, int imageWidth, int imageHeight)
    {
        var z = Math.Clamp(zoom, MinZoom, MaxZoom);
        Set(z, Math.Round((viewWidth - (imageWidth * z)) / 2), Math.Round((viewHeight - (imageHeight * z)) / 2));
    }
}
