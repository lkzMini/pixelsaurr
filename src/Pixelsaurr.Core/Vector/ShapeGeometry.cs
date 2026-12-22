using System.Text.Json.Serialization;

namespace Pixelsaurr.Core.Vector;

/// <summary>
/// Shape geometry in the object's local coordinates. Immutable: editing a shape swaps the record, which keeps
/// undo trivial and lets renderers cache the built path per instance. Moving, scaling or rotating never touches
/// it (that is <see cref="VectorNode.Transform"/>); booleans and "convert to path" do.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(RectangleGeometry), "rectangle")]
[JsonDerivedType(typeof(EllipseGeometry), "ellipse")]
[JsonDerivedType(typeof(LineGeometry), "line")]
[JsonDerivedType(typeof(PolygonGeometry), "polygon")]
[JsonDerivedType(typeof(PathGeometry), "path")]
[JsonDerivedType(typeof(TextGeometry), "text")]
[JsonDerivedType(typeof(ImageGeometry), "image")]
public abstract record ShapeGeometry
{
    /// <summary>False for open geometry (lines) that only a stroke makes visible.</summary>
    public virtual bool CanFill => true;
}

/// <summary>Rectangle from (0,0) to (Width,Height) with rounded corners.</summary>
public sealed record RectangleGeometry(double Width, double Height, double CornerRadius = 0) : ShapeGeometry;

/// <summary>Ellipse inscribed in (0,0)–(Width,Height).</summary>
public sealed record EllipseGeometry(double Width, double Height) : ShapeGeometry;

public sealed record LineGeometry(Point2 Start, Point2 End) : ShapeGeometry
{
    public override bool CanFill => false;
}

/// <summary>Regular polygon or star centered on (0,0); the first vertex points up.</summary>
public sealed record PolygonGeometry(int Points, double Radius, bool IsStar = false, double InnerRatio = 0.5) : ShapeGeometry;

public enum FillRule
{
    NonZero,
    EvenOdd,
}

public enum NodeKind
{
    /// <summary>Handles move independently (or there are none).</summary>
    Corner,

    /// <summary>Handles stay collinear through the anchor.</summary>
    Smooth,
}

/// <summary>An anchor with its incoming and outgoing cubic Bézier handles (equal to the anchor when absent).</summary>
public sealed record PathNode(Point2 Anchor, Point2 In, Point2 Out, NodeKind Kind = NodeKind.Corner)
{
    public static PathNode Corner(Point2 anchor) => new(anchor, anchor, anchor);

    public static PathNode Corner(double x, double y) => Corner(new Point2(x, y));

    public bool HasIn => In != Anchor;

    public bool HasOut => Out != Anchor;
}

public sealed record PathFigure(IReadOnlyList<PathNode> Nodes, bool IsClosed)
{
    public bool Equals(PathFigure? other) => other is not null && IsClosed == other.IsClosed && Nodes.SequenceEqual(other.Nodes);

    public override int GetHashCode() => HashCode.Combine(Nodes.Count, IsClosed);
}

/// <summary>Free-form path made of cubic Bézier figures (pen, pencil, booleans, imported SVG).</summary>
public sealed record PathGeometry(IReadOnlyList<PathFigure> Figures, FillRule FillRule = FillRule.NonZero) : ShapeGeometry
{
    public override bool CanFill => Figures.Any(f => f.IsClosed || f.Nodes.Count > 2);

    public bool Equals(PathGeometry? other) => other is not null && FillRule == other.FillRule && Figures.SequenceEqual(other.Figures);

    public override int GetHashCode() => HashCode.Combine(Figures.Count, FillRule);
}

public enum TextAlignment
{
    Left,
    Center,
    Right,
}

/// <summary>Text whose baseline of the first line starts at (0,0); lines are split on '\n'.</summary>
public sealed record TextGeometry(string Text, string FontFamily, double FontSize, bool Bold = false, bool Italic = false, TextAlignment Alignment = TextAlignment.Left) : ShapeGeometry;

/// <summary>A placed raster image, stored in <see cref="Documents.VectorDocument.Images"/> under <paramref name="ImageId"/>.</summary>
public sealed record ImageGeometry(string ImageId, double Width, double Height) : ShapeGeometry;
