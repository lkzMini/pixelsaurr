using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

public static class SkiaConvert
{
    public static SKMatrix ToSkia(this Matrix2D m) => new((float)m.A, (float)m.C, (float)m.E, (float)m.B, (float)m.D, (float)m.F, 0, 0, 1);

    public static Matrix2D ToMatrix(this SKMatrix m) => new(m.ScaleX, m.SkewY, m.SkewX, m.ScaleY, m.TransX, m.TransY);

    public static SKPoint ToSkia(this Point2 p) => new((float)p.X, (float)p.Y);

    public static Point2 ToPoint(this SKPoint p) => new(p.X, p.Y);

    public static SKRect ToSkia(this Rect2 r) => SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);

    public static Rect2 ToRect(this SKRect r) => new(r.Left, r.Top, r.Width, r.Height);

    public static SKColor ToSkia(this RgbaColor c) => new(c.R, c.G, c.B, c.A);

    public static RgbaColor ToRgba(this SKColor c) => new(c.Red, c.Green, c.Blue, c.Alpha);

    public static SKStrokeCap ToSkia(this StrokeCap cap) => cap switch
    {
        StrokeCap.Round => SKStrokeCap.Round,
        StrokeCap.Square => SKStrokeCap.Square,
        _ => SKStrokeCap.Butt,
    };

    public static SKStrokeJoin ToSkia(this StrokeJoin join) => join switch
    {
        StrokeJoin.Round => SKStrokeJoin.Round,
        StrokeJoin.Bevel => SKStrokeJoin.Bevel,
        _ => SKStrokeJoin.Miter,
    };
}
