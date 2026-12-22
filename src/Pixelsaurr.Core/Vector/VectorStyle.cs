using System.Text.Json;
using System.Text.Json.Serialization;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Vector;

/// <summary>Fill or stroke paint. Gradient coordinates are relative to the shape's local bounds (0..1), as SVG objectBoundingBox.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SolidPaint), "solid")]
[JsonDerivedType(typeof(LinearGradientPaint), "linear")]
[JsonDerivedType(typeof(RadialGradientPaint), "radial")]
public abstract record VectorPaint
{
    /// <summary>Color shown in a single-color swatch (the first stop of a gradient).</summary>
    public abstract RgbaColor MainColor { get; }
}

public sealed record SolidPaint(RgbaColor Color) : VectorPaint
{
    public override RgbaColor MainColor => Color;
}

public sealed record GradientStop(double Offset, RgbaColor Color);

public abstract record GradientPaint(IReadOnlyList<GradientStop> Stops) : VectorPaint
{
    public override RgbaColor MainColor => Stops.Count > 0 ? Stops[0].Color : RgbaColor.Black;

    public virtual bool Equals(GradientPaint? other) =>
        other is not null && EqualityContract == other.EqualityContract && Stops.SequenceEqual(other.Stops);

    public override int GetHashCode() => Stops.Aggregate(EqualityContract.GetHashCode(), (h, s) => HashCode.Combine(h, s));
}

public sealed record LinearGradientPaint(Point2 Start, Point2 End, IReadOnlyList<GradientStop> Stops) : GradientPaint(Stops)
{
    public static LinearGradientPaint Between(RgbaColor from, RgbaColor to, double angleDegrees = 0)
    {
        var r = angleDegrees * Math.PI / 180;
        var (sin, cos) = Math.SinCos(r);
        return new LinearGradientPaint(new Point2(0.5 - (cos / 2), 0.5 - (sin / 2)), new Point2(0.5 + (cos / 2), 0.5 + (sin / 2)), [new(0, from), new(1, to)]);
    }

    /// <summary>The same colors in another direction, around the middle of the gradient.</summary>
    public LinearGradientPaint WithAngle(double angleDegrees)
    {
        var middle = new Point2((Start.X + End.X) / 2, (Start.Y + End.Y) / 2);
        var half = Point2.Distance(Start, End) / 2;
        var (sin, cos) = Math.SinCos(angleDegrees * Math.PI / 180);
        return this with
        {
            Start = new Point2(middle.X - (cos * half), middle.Y - (sin * half)),
            End = new Point2(middle.X + (cos * half), middle.Y + (sin * half)),
        };
    }

    public double AngleDegrees => Math.Atan2(End.Y - Start.Y, End.X - Start.X) * 180 / Math.PI;

    public bool Equals(LinearGradientPaint? other) => base.Equals(other) && Start == other.Start && End == other.End;

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Start, End);
}

public sealed record RadialGradientPaint(Point2 Center, double Radius, IReadOnlyList<GradientStop> Stops) : GradientPaint(Stops)
{
    public static RadialGradientPaint Between(RgbaColor center, RgbaColor edge) => new(new Point2(0.5, 0.5), 0.5, [new(0, center), new(1, edge)]);

    public bool Equals(RadialGradientPaint? other) => base.Equals(other) && Center == other.Center && Radius == other.Radius;

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Center, Radius);
}

public enum StrokeCap
{
    Butt,
    Round,
    Square,
}

public enum StrokeJoin
{
    Miter,
    Round,
    Bevel,
}

/// <summary>Stroke of a shape; the width is in the shape's local units, so it scales with the object's transform.</summary>
public sealed record StrokeStyle(VectorPaint Paint, double Width, IReadOnlyList<double> Dash, StrokeCap Cap = StrokeCap.Butt, StrokeJoin Join = StrokeJoin.Miter, double MiterLimit = 4)
{
    public static StrokeStyle Solid(RgbaColor color, double width) => new(new SolidPaint(color), width, []);

    /// <summary>The stroke that looks the same once the geometry itself is made <paramref name="factor"/> times bigger.</summary>
    public StrokeStyle Scaled(double factor) => this with { Width = Width * factor, Dash = [.. Dash.Select(d => d * factor)] };

    public bool Equals(StrokeStyle? other) =>
        other is not null && Paint == other.Paint && Width == other.Width && Dash.SequenceEqual(other.Dash)
        && Cap == other.Cap && Join == other.Join && MiterLimit == other.MiterLimit;

    public override int GetHashCode() => HashCode.Combine(Paint, Width, Dash.Count, Cap, Join, MiterLimit);
}

public sealed record ShapeStyle(VectorPaint? Fill, StrokeStyle? Stroke)
{
    public static readonly ShapeStyle Default = new(new SolidPaint(new RgbaColor(0x4A, 0x90, 0xE2)), StrokeStyle.Solid(RgbaColor.Black, 1));
}

/// <summary>Writes colors as "#RRGGBB" / "#RRGGBBAA" in project files.</summary>
public sealed class RgbaColorJsonConverter : JsonConverter<RgbaColor>
{
    public override RgbaColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        RgbaColor.FromHex(reader.GetString() ?? throw new JsonException("color expected"));

    public override void Write(Utf8JsonWriter writer, RgbaColor value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToHex());
}
