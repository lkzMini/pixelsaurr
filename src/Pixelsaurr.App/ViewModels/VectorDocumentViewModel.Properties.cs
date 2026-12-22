using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;
using RectangleGeometry = Pixelsaurr.Core.Vector.RectangleGeometry;

namespace Pixelsaurr.App.ViewModels;

public enum FillKind
{
    None,
    Solid,
    Linear,
    Radial,
}


/// <summary>
/// Properties panel. It shows the first selected shape; a change applies only that aspect to every selected shape
/// (one undo step) and also becomes the style of the next object drawn. With nothing selected it edits that style.
/// </summary>
public sealed partial class VectorDocumentViewModel
{
    private bool _syncing;

    public ShapeStyle CurrentStyle { get; private set; } = ShapeStyle.Default;

    public IReadOnlyList<Choice<FillKind>> FillKinds { get; } =
        Enum.GetValues<FillKind>().Select(k => new Choice<FillKind>(k, Loc["Fill_" + k])).ToList();

    public IReadOnlyList<Choice<StrokeCap>> StrokeCaps { get; } =
        Enum.GetValues<StrokeCap>().Select(k => new Choice<StrokeCap>(k, Loc["Cap_" + k])).ToList();

    public IReadOnlyList<Choice<StrokeJoin>> StrokeJoins { get; } =
        Enum.GetValues<StrokeJoin>().Select(k => new Choice<StrokeJoin>(k, Loc["Join_" + k])).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGradientFill), nameof(IsLinearFill), nameof(HasFillColor))]
    public partial Choice<FillKind>? SelectedFillKind { get; set; }

    public bool HasFillColor => SelectedFillKind?.Value is FillKind.Solid or FillKind.Linear or FillKind.Radial;

    public bool IsGradientFill => SelectedFillKind?.Value is FillKind.Linear or FillKind.Radial;

    public bool IsLinearFill => SelectedFillKind?.Value is FillKind.Linear;

    [ObservableProperty]
    public partial Color FillColor { get; set; } = Color.FromRgb(0x4A, 0x90, 0xE2);

    [ObservableProperty]
    public partial Color FillColor2 { get; set; } = Colors.White;

    [ObservableProperty]
    public partial double GradientAngle { get; set; }

    [ObservableProperty]
    public partial bool HasStroke { get; set; } = true;

    [ObservableProperty]
    public partial Color StrokeColor { get; set; } = Colors.Black;

    [ObservableProperty]
    public partial double StrokeWidth { get; set; } = 1;

    /// <summary>Dash lengths separated by spaces ("4 2"); empty for a solid line.</summary>
    [ObservableProperty]
    public partial string DashText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Choice<StrokeCap>? SelectedCap { get; set; }

    [ObservableProperty]
    public partial Choice<StrokeJoin>? SelectedJoin { get; set; }

    [ObservableProperty]
    public partial double ObjectOpacity { get; set; } = 100;

    [ObservableProperty]
    public partial double CornerRadius { get; set; }

    [ObservableProperty]
    public partial int PolygonPoints { get; set; } = 5;

    [ObservableProperty]
    public partial bool PolygonIsStar { get; set; } = true;

    /// <summary>Inner radius of a star as a fraction of the outer one.</summary>
    [ObservableProperty]
    public partial double StarInnerRatio { get; set; } = 0.5;

    [ObservableProperty]
    public partial double PosX { get; set; }

    [ObservableProperty]
    public partial double PosY { get; set; }

    [ObservableProperty]
    public partial double SizeWidth { get; set; }

    [ObservableProperty]
    public partial double SizeHeight { get; set; }

    [ObservableProperty]
    public partial double RotationAngle { get; set; }

    public bool ShowShapeOptions => ActiveTool is VectorToolKind.Rectangle or VectorToolKind.Polygon
        || SelectedShapes().Any(s => s.Geometry is RectangleGeometry or PolygonGeometry);

    public bool ShowCornerRadius => ActiveTool == VectorToolKind.Rectangle || SelectedShapes().Any(s => s.Geometry is RectangleGeometry);

    public bool ShowPolygonOptions => ActiveTool == VectorToolKind.Polygon || SelectedShapes().Any(s => s.Geometry is PolygonGeometry);

    public bool ShowRotation => SceneOperations.Topmost(Selection).Count == 1;

    /// <summary>Shapes affected by style edits: the selected shapes and every shape inside selected groups.</summary>
    public IEnumerable<VectorShape> SelectedShapes() =>
        Selection.SelectMany(n => n is VectorGroup g ? g.Descendants().Prepend(g) : [n]).OfType<VectorShape>().Distinct();

    /// <summary>Reads the panel from the selection (or the current style when nothing is selected).</summary>
    public void RefreshProperties()
    {
        _syncing = true;
        try
        {
            var first = SelectedShapes().FirstOrDefault();
            var style = first?.Style ?? CurrentStyle;
            var (kind, color, color2, angle) = style.Fill switch
            {
                SolidPaint s => (FillKind.Solid, s.Color, (RgbaColor?)null, (double?)null),
                LinearGradientPaint l => (FillKind.Linear, l.Stops[0].Color, l.Stops[^1].Color, l.AngleDegrees),
                RadialGradientPaint r => (FillKind.Radial, r.Stops[0].Color, r.Stops[^1].Color, null),
                _ => (FillKind.None, (RgbaColor?)null ?? RgbaColor.Black, null, null),
            };
            SelectedFillKind = FillKinds.First(k => k.Value == kind);
            if (kind != FillKind.None)
            {
                FillColor = ToColor(color);
            }

            if (color2 is { } c2)
            {
                FillColor2 = ToColor(c2);
            }

            if (angle is { } a)
            {
                GradientAngle = Math.Round(a, 1);
            }

            HasStroke = style.Stroke is not null;
            if (style.Stroke is { } stroke)
            {
                StrokeColor = ToColor(stroke.Paint.MainColor);
                StrokeWidth = stroke.Width;
                DashText = string.Join(' ', stroke.Dash.Select(d => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
                SelectedCap = StrokeCaps.First(c => c.Value == stroke.Cap);
                SelectedJoin = StrokeJoins.First(j => j.Value == stroke.Join);
            }

            ObjectOpacity = Math.Round((SceneOperations.Topmost(Selection).FirstOrDefault()?.Opacity ?? 1) * 100);
            switch (first?.Geometry)
            {
                case RectangleGeometry r:
                    CornerRadius = r.CornerRadius;
                    break;
                case PolygonGeometry p:
                    PolygonPoints = p.Points;
                    PolygonIsStar = p.IsStar;
                    StarInnerRatio = p.InnerRatio;
                    break;
            }

            if (SceneQuery.SelectionBounds(SceneOperations.Topmost(Selection)) is { } bounds)
            {
                PosX = Math.Round(bounds.X, 2);
                PosY = Math.Round(bounds.Y, 2);
                SizeWidth = Math.Round(bounds.Width, 2);
                SizeHeight = Math.Round(bounds.Height, 2);
            }

            if (TurnedFrame() is { } turned)
            {
                (SizeWidth, SizeHeight) = (Math.Round(turned.Width, 2), Math.Round(turned.Height, 2));
            }

            RotationAngle = ShowRotation ? Math.Round(SceneOperations.Topmost(Selection)[0].WorldTransform.RotationDegrees, 2) : 0;
            if (Selection.Count == 1)
            {
                RenameText = Selection[0].Name;
            }

            RefreshTextProperties();
        }
        finally
        {
            _syncing = false;
        }

        OnPropertyChanged(nameof(ShowShapeOptions));
        OnPropertyChanged(nameof(ShowCornerRadius));
        OnPropertyChanged(nameof(ShowPolygonOptions));
        OnPropertyChanged(nameof(ShowRotation));
    }

    public static Color ToColor(RgbaColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    public static RgbaColor ToRgba(Color c) => new(c.R, c.G, c.B, c.A);

    /// <summary>The frame of a single rotated or slanted object: its size is measured along its own sides.</summary>
    private (SelectionFrame Frame, double Width, double Height)? TurnedFrame()
    {
        if (!ShowRotation || Frame() is not { } frame)
        {
            return null;
        }

        var m = frame.ToWorld;
        return Math.Abs(m.B) < 1e-9 && Math.Abs(m.C) < 1e-9
            ? null
            : (frame, frame.Local.Width * Math.Sqrt((m.A * m.A) + (m.B * m.B)), frame.Local.Height * Math.Sqrt((m.C * m.C) + (m.D * m.D)));
    }

    /// <summary>Each shape keeps its own colors when only the kind of fill changes.</summary>
    private VectorPaint? WithKind(VectorPaint? fill, FillKind kind) => (kind, fill) switch
    {
        (FillKind.None, _) => null,
        (FillKind.Solid, SolidPaint) or (FillKind.Linear, LinearGradientPaint) or (FillKind.Radial, RadialGradientPaint) => fill,
        (FillKind.Solid, _) => new SolidPaint(fill?.MainColor ?? ToRgba(FillColor)),
        (FillKind.Linear, GradientPaint gradient) => LinearGradientPaint.Between(default, default, GradientAngle) with { Stops = gradient.Stops },
        (FillKind.Radial, GradientPaint gradient) => RadialGradientPaint.Between(default, default) with { Stops = gradient.Stops },
        (FillKind.Linear, _) => LinearGradientPaint.Between(fill?.MainColor ?? ToRgba(FillColor), ToRgba(FillColor2), GradientAngle),
        _ => RadialGradientPaint.Between(fill?.MainColor ?? ToRgba(FillColor), ToRgba(FillColor2)),
    };

    /// <summary>Changes the only color, or one end of a gradient; the colors in between stay.</summary>
    private static ShapeStyle WithColor(ShapeStyle style, RgbaColor color, Index stop)
    {
        if (style.Fill is not GradientPaint { Stops.Count: > 0 } gradient)
        {
            return style with { Fill = new SolidPaint(color) };
        }

        var stops = gradient.Stops.ToArray();
        stops[stop] = stops[stop] with { Color = color };
        return style with { Fill = gradient with { Stops = stops } };
    }

    private List<double> ParseDash() =>
        DashText.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1)
            .Where(v => v > 0).ToList();

    private StrokeStyle BuildStroke(StrokeStyle? existing) =>
        new(new SolidPaint(ToRgba(StrokeColor)), Math.Max(0, StrokeWidth), ParseDash(), SelectedCap?.Value ?? StrokeCap.Butt, SelectedJoin?.Value ?? StrokeJoin.Miter, existing?.MiterLimit ?? 4);

    /// <summary>Applies one aspect of the style to the selected shapes and to the style of new objects.</summary>
    private void ChangeStyle(Func<ShapeStyle, ShapeStyle> change, string description = "Vec_Style")
    {
        if (_syncing)
        {
            return;
        }

        CurrentStyle = change(CurrentStyle);
        var shapes = SelectedShapes().Where(s => !s.IsEffectivelyLocked).ToList();
        if (shapes.Count == 0)
        {
            return;
        }

        var edit = new SceneEdit(_document, shapes);
        foreach (var shape in shapes)
        {
            shape.Style = change(shape.Style);
        }

        edit.Commit(description);
    }

    private void ChangeShapes(Action<VectorShape> change, string description)
    {
        if (_syncing)
        {
            return;
        }

        var shapes = SelectedShapes().Where(s => !s.IsEffectivelyLocked).ToList();
        if (shapes.Count == 0)
        {
            return;
        }

        var edit = new SceneEdit(_document, shapes);
        foreach (var shape in shapes)
        {
            change(shape);
        }

        edit.Commit(description);
    }

    partial void OnSelectedFillKindChanged(Choice<FillKind>? value) => ChangeStyle(s => s with { Fill = WithKind(s.Fill, value?.Value ?? FillKind.None) });

    partial void OnFillColorChanged(Color value) => ChangeStyle(s => WithColor(s, ToRgba(value), 0));

    partial void OnFillColor2Changed(Color value) =>
        ChangeStyle(s => s.Fill is GradientPaint ? WithColor(s, ToRgba(value), ^1) : s);

    partial void OnGradientAngleChanged(double value) =>
        ChangeStyle(s => s.Fill is LinearGradientPaint linear ? s with { Fill = linear.WithAngle(value) } : s);

    partial void OnHasStrokeChanged(bool value) => ChangeStyle(s => s with { Stroke = value ? BuildStroke(s.Stroke) : null });

    partial void OnStrokeColorChanged(Color value) =>
        ChangeStyle(s => s with { Stroke = (s.Stroke ?? BuildStroke(null)) with { Paint = new SolidPaint(ToRgba(value)) } });

    partial void OnStrokeWidthChanged(double value) =>
        ChangeStyle(s => s with { Stroke = (s.Stroke ?? BuildStroke(null)) with { Width = Math.Max(0, value) } });

    partial void OnDashTextChanged(string value) => ChangeStyle(s => s with { Stroke = (s.Stroke ?? BuildStroke(null)) with { Dash = ParseDash() } });

    partial void OnSelectedCapChanged(Choice<StrokeCap>? value) =>
        ChangeStyle(s => s with { Stroke = (s.Stroke ?? BuildStroke(null)) with { Cap = value?.Value ?? StrokeCap.Butt } });

    partial void OnSelectedJoinChanged(Choice<StrokeJoin>? value) =>
        ChangeStyle(s => s with { Stroke = (s.Stroke ?? BuildStroke(null)) with { Join = value?.Value ?? StrokeJoin.Miter } });

    partial void OnObjectOpacityChanged(double value)
    {
        if (_syncing)
        {
            return;
        }

        var nodes = SceneOperations.Topmost(Selection).Where(n => !n.IsEffectivelyLocked).ToList();
        var edit = new SceneEdit(_document, nodes);
        foreach (var node in nodes)
        {
            node.Opacity = Math.Clamp(value / 100, 0, 1);
        }

        edit.Commit("Vec_Opacity");
    }

    partial void OnCornerRadiusChanged(double value) =>
        ChangeShapes(s => s.Geometry = s.Geometry is RectangleGeometry r ? r with { CornerRadius = Math.Max(0, value) } : s.Geometry, "Vec_Geometry");

    partial void OnPolygonPointsChanged(int value) =>
        ChangeShapes(s => s.Geometry = s.Geometry is PolygonGeometry p ? p with { Points = Math.Clamp(value, 3, 100) } : s.Geometry, "Vec_Geometry");

    partial void OnPolygonIsStarChanged(bool value) =>
        ChangeShapes(s => s.Geometry = s.Geometry is PolygonGeometry p ? p with { IsStar = value } : s.Geometry, "Vec_Geometry");

    partial void OnStarInnerRatioChanged(double value) =>
        ChangeShapes(s => s.Geometry = s.Geometry is PolygonGeometry p ? p with { InnerRatio = Math.Clamp(value, 0.05, 1) } : s.Geometry, "Vec_Geometry");

    partial void OnPosXChanged(double value) => TransformSelection(b => Matrix2D.Translation(value - b.X, 0));

    partial void OnPosYChanged(double value) => TransformSelection(b => Matrix2D.Translation(0, value - b.Y));

    partial void OnSizeWidthChanged(double value) =>
        TransformSelection(b => TurnedFrame() is { } t ? ScaleTurned(t.Frame, value / t.Width, 1) : b.Width <= 1e-9 || value <= 0 ? Matrix2D.Identity : Matrix2D.Scale(value / b.Width, 1, new Point2(b.X, b.Y)));

    partial void OnSizeHeightChanged(double value) =>
        TransformSelection(b => TurnedFrame() is { } t ? ScaleTurned(t.Frame, 1, value / t.Height) : b.Height <= 1e-9 || value <= 0 ? Matrix2D.Identity : Matrix2D.Scale(1, value / b.Height, new Point2(b.X, b.Y)));

    private static Matrix2D ScaleTurned(SelectionFrame frame, double sx, double sy) =>
        sx > 0 && sy > 0 && double.IsFinite(sx) && double.IsFinite(sy)
            ? frame.ToWorld.Invert() * Matrix2D.Scale(sx, sy, new Point2(frame.Local.X, frame.Local.Y)) * frame.ToWorld
            : Matrix2D.Identity;

    partial void OnRotationAngleChanged(double value)
    {
        if (_syncing || !ShowRotation || Frame() is not { } frame)
        {
            return;
        }

        var current = SceneOperations.Topmost(Selection)[0].WorldTransform.RotationDegrees;
        TransformSelection(_ => Matrix2D.Rotation(value - current, frame.Center));
    }

    /// <summary>Applies a document-space transform, computed from the selection bounds, as one undo step.</summary>
    private void TransformSelection(Func<Rect2, Matrix2D> build)
    {
        if (_syncing)
        {
            return;
        }

        var nodes = SceneOperations.Topmost(Selection).Where(n => !n.IsEffectivelyLocked).ToList();
        if (SceneQuery.SelectionBounds(nodes) is not { } bounds)
        {
            return;
        }

        var matrix = build(bounds);
        if (matrix.IsIdentity)
        {
            return;
        }

        var edit = new SceneEdit(_document, nodes);
        foreach (var node in nodes)
        {
            SceneOperations.ApplyWorld(node, matrix);
        }

        edit.Commit("Vec_Transform");
    }
}
