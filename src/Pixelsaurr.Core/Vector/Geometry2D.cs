namespace Pixelsaurr.Core.Vector;

public readonly record struct Point2(double X, double Y)
{
    public static Point2 operator +(Point2 a, Point2 b) => new(a.X + b.X, a.Y + b.Y);

    public static Point2 operator -(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);

    public static Point2 operator *(Point2 a, double k) => new(a.X * k, a.Y * k);

    public double Length => Math.Sqrt((X * X) + (Y * Y));

    public static double Distance(Point2 a, Point2 b) => (a - b).Length;

    public static Point2 Lerp(Point2 a, Point2 b, double t) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));
}

public readonly record struct Rect2(double X, double Y, double Width, double Height)
{
    public static readonly Rect2 Empty = new(0, 0, 0, 0);

    public double Left => X;

    public double Top => Y;

    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CenterX => X + (Width / 2);

    public double CenterY => Y + (Height / 2);

    public Point2 Center => new(CenterX, CenterY);

    public bool IsEmpty => Width <= 0 && Height <= 0;

    public static Rect2 FromPoints(Point2 a, Point2 b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));

    public static Rect2 FromEdges(double left, double top, double right, double bottom) => new(left, top, right - left, bottom - top);

    public Rect2 Union(Rect2 other) =>
        FromEdges(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    public Rect2 Inflate(double amount) => new(X - amount, Y - amount, Width + (2 * amount), Height + (2 * amount));

    public bool Contains(Point2 p) => p.X >= Left && p.X <= Right && p.Y >= Top && p.Y <= Bottom;

    public bool Contains(Rect2 r) => r.Left >= Left && r.Right <= Right && r.Top >= Top && r.Bottom <= Bottom;

    public bool Intersects(Rect2 r) => r.Left <= Right && r.Right >= Left && r.Top <= Bottom && r.Bottom >= Top;

    public IEnumerable<Point2> Corners()
    {
        yield return new Point2(Left, Top);
        yield return new Point2(Right, Top);
        yield return new Point2(Right, Bottom);
        yield return new Point2(Left, Bottom);
    }

    public static Rect2? UnionAll(IEnumerable<Rect2> rects)
    {
        Rect2? result = null;
        foreach (var rect in rects)
        {
            result = result is { } r ? r.Union(rect) : rect;
        }

        return result;
    }
}

/// <summary>
/// 2D affine transform with SVG's convention <c>matrix(a b c d e f)</c>:
/// x' = a·x + c·y + e, y' = b·x + d·y + f. <c>first * second</c> applies <c>first</c>, then <c>second</c>.
/// </summary>
public readonly record struct Matrix2D(double A, double B, double C, double D, double E, double F)
{
    public static readonly Matrix2D Identity = new(1, 0, 0, 1, 0, 0);

    public bool IsIdentity => this == Identity;

    public double Determinant => (A * D) - (B * C);

    /// <summary>Average linear scale, used to scale stroke widths and tolerances.</summary>
    public double UniformScale => Math.Sqrt(Math.Abs(Determinant));

    /// <summary>Rotation of the x axis in degrees.</summary>
    public double RotationDegrees => Math.Atan2(B, A) * 180 / Math.PI;

    public static Matrix2D Translation(double dx, double dy) => new(1, 0, 0, 1, dx, dy);

    public static Matrix2D Scale(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);

    public static Matrix2D Scale(double sx, double sy, Point2 origin) =>
        Translation(-origin.X, -origin.Y) * Scale(sx, sy) * Translation(origin.X, origin.Y);

    public static Matrix2D Rotation(double degrees)
    {
        var r = degrees * Math.PI / 180;
        var (sin, cos) = Math.SinCos(r);
        return new Matrix2D(cos, sin, -sin, cos, 0, 0);
    }

    public static Matrix2D Rotation(double degrees, Point2 origin) =>
        Translation(-origin.X, -origin.Y) * Rotation(degrees) * Translation(origin.X, origin.Y);

    public static Matrix2D operator *(Matrix2D first, Matrix2D second) => new(
        (first.A * second.A) + (first.B * second.C),
        (first.A * second.B) + (first.B * second.D),
        (first.C * second.A) + (first.D * second.C),
        (first.C * second.B) + (first.D * second.D),
        (first.E * second.A) + (first.F * second.C) + second.E,
        (first.E * second.B) + (first.F * second.D) + second.F);

    public Point2 Transform(Point2 p) => new((A * p.X) + (C * p.Y) + E, (B * p.X) + (D * p.Y) + F);

    public Point2 TransformVector(Point2 v) => new((A * v.X) + (C * v.Y), (B * v.X) + (D * v.Y));

    public Rect2 TransformBounds(Rect2 rect)
    {
        var points = rect.Corners().Select(Transform).ToArray();
        return Rect2.FromEdges(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }

    public bool TryInvert(out Matrix2D inverse)
    {
        var det = Determinant;
        if (Math.Abs(det) < 1e-12)
        {
            inverse = Identity;
            return false;
        }

        inverse = new Matrix2D(D / det, -B / det, -C / det, A / det, ((C * F) - (D * E)) / det, ((B * E) - (A * F)) / det);
        return true;
    }

    public Matrix2D Invert() => TryInvert(out var inverse) ? inverse : Identity;

    public bool NearlyEquals(Matrix2D other, double epsilon = 1e-9) =>
        Math.Abs(A - other.A) < epsilon && Math.Abs(B - other.B) < epsilon && Math.Abs(C - other.C) < epsilon
        && Math.Abs(D - other.D) < epsilon && Math.Abs(E - other.E) < epsilon && Math.Abs(F - other.F) < epsilon;
}
