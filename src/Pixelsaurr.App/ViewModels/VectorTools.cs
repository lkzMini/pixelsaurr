using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;

namespace Pixelsaurr.App.ViewModels;

public enum VectorToolKind
{
    Select,
    DirectSelect,
    Rectangle,
    Ellipse,
    Line,
    Polygon,
    Pen,
    Pencil,
    Text,
}

/// <summary>A tool of the illustration editor; the document view model forwards canvas input to the active one.</summary>
public abstract class VectorTool(VectorDocumentViewModel host)
{
    protected VectorDocumentViewModel Host { get; } = host;

    protected VectorDocument Document => Host.VectorDocument;

    public virtual StandardCursorType CursorAt(Point2 point) => StandardCursorType.Cross;

    public virtual void Pressed(CanvasPointer input)
    {
    }

    public virtual void Moved(CanvasPointer input, bool isPressed)
    {
    }

    public virtual void Released(CanvasPointer input)
    {
    }

    /// <summary>Enter, Escape, arrows… Returns true when handled.</summary>
    public virtual bool Key(Key key, KeyModifiers modifiers) => false;

    public virtual void DrawOverlay(VectorOverlay overlay)
    {
    }

    /// <summary>Something is half done (a drag, an open path); undoing takes that back before anything else.</summary>
    public virtual bool IsWorking => false;

    /// <summary>Undo in the middle of an interaction.</summary>
    public virtual void StepBack() => Deactivate();

    /// <summary>The user switched tools or pressed Escape: drop any unfinished interaction.</summary>
    public virtual void Deactivate()
    {
    }

    /// <summary>The document is about to be saved or changed by a command: keep what the interaction did so far.</summary>
    public virtual void Finish() => Deactivate();

    protected static Point2 At(CanvasPointer input) => new(input.X, input.Y);
}

/// <summary>
/// Selection tool: click (Shift adds or removes), marquee, and the frame handles to move, scale (Shift keeps the
/// proportions, Alt scales from the center) and rotate (outside a corner; Shift snaps to 15°). The objects are
/// changed live while dragging and the whole drag becomes one undo step on release.
/// </summary>
public sealed class SelectTool(VectorDocumentViewModel host) : VectorTool(host)
{
    private const double HandleRadius = 6;
    private const double RotateReach = 22;

    private enum Mode
    {
        None,
        Marquee,
        Move,
        Scale,
        Rotate,
    }

    private Mode _mode;
    private Point2 _start;
    private Point2 _current;
    private bool _additive;
    private SceneEdit? _edit;
    private Dictionary<VectorNode, Matrix2D> _originals = [];
    private SelectionFrame? _frame;
    private (double U, double V) _handle;
    private Rect2 _startBounds;
    private List<Rect2> _targets = [];
    private IReadOnlyList<SnapGuide> _guides = [];

    public override bool IsWorking => _mode != Mode.None;

    public override StandardCursorType CursorAt(Point2 point) => (_mode == Mode.None ? HitHandle(point) : (_mode, _handle)) switch
    {
        (Mode.Rotate, _) => StandardCursorType.Hand,
        (Mode.Scale, (0.5, _)) => StandardCursorType.SizeNorthSouth,
        (Mode.Scale, (_, 0.5)) => StandardCursorType.SizeWestEast,
        (Mode.Scale, (0, 0) or (1, 1)) => StandardCursorType.TopLeftCorner,
        (Mode.Scale, _) => StandardCursorType.TopRightCorner,
        (Mode.Move, _) => StandardCursorType.SizeAll,
        _ => StandardCursorType.Arrow,
    };

    public override void Pressed(CanvasPointer input)
    {
        if (input.IsRightButton)
        {
            return;
        }

        _start = _current = At(input);
        _guides = [];
        var (mode, handle) = HitHandle(_start);
        if (mode != Mode.None)
        {
            _handle = handle;
            Begin(mode);
            return;
        }

        if (input.ClickCount >= 2 && SceneQuery.HitTest(Document, _start, VectorDocumentViewModel.HitTolerancePixels / Host.Display.Viewport.Zoom) is { Geometry: TextGeometry } text)
        {
            _mode = Mode.None;
            _ = Host.EditTextAsync(text);
            return;
        }

        if (Host.HitSelectable(_start) is { } hit)
        {
            if (input.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                Host.ToggleSelected(hit);
                _mode = Mode.None;
                return;
            }

            if (!Host.Selection.Contains(hit))
            {
                Host.SetSelection([hit]);
            }

            if (input.Modifiers.HasFlag(KeyModifiers.Alt))
            {
                Host.SetSelection(SceneOperations.Duplicate(Document, Host.Selection, 0, 0, "Vec_Duplicate"));
            }

            Begin(Mode.Move);
            return;
        }

        _additive = input.Modifiers.HasFlag(KeyModifiers.Shift);
        if (!_additive)
        {
            Host.SetSelection([]);
        }

        _mode = Mode.Marquee;
    }

    private void Begin(Mode mode)
    {
        _mode = mode;
        var nodes = SceneOperations.Topmost(Host.Selection).Where(n => !n.IsEffectivelyLocked).ToList();
        if (nodes.Count == 0)
        {
            _mode = Mode.None;
            return;
        }

        _frame = Host.Frame();
        _edit = new SceneEdit(Document, nodes);
        _originals = nodes.ToDictionary(n => n, n => n.Transform);
        _startBounds = SceneQuery.SelectionBounds(nodes) ?? new Rect2(_start.X, _start.Y, 0, 0);
        _targets = Host.SnapTargets(nodes);
        Host.Display.SetLive(nodes.ToHashSet());
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (!isPressed || _mode == Mode.None)
        {
            return;
        }

        _current = At(input);
        switch (_mode)
        {
            case Mode.Marquee:
                Host.RedrawOverlay();
                return;
            case Mode.Move:
                Apply(MoveMatrix(input.Modifiers));
                break;
            case Mode.Scale:
                Apply(ScaleMatrix(input.Modifiers));
                break;
            case Mode.Rotate:
                Apply(RotateMatrix(input.Modifiers));
                break;
        }
    }

    private void Apply(Matrix2D world)
    {
        foreach (var (node, original) in _originals)
        {
            var parent = node.ParentWorldTransform;
            node.Transform = original * parent * world * parent.Invert();
        }

        Host.Display.InvalidateLive();
        Host.RedrawOverlay();
    }

    private Matrix2D MoveMatrix(KeyModifiers modifiers)
    {
        var delta = _current - _start;
        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            delta = Math.Abs(delta.X) >= Math.Abs(delta.Y) ? delta with { Y = 0 } : delta with { X = 0 };
        }

        var moved = _startBounds with { X = _startBounds.X + delta.X, Y = _startBounds.Y + delta.Y };
        var snap = Snapping.SnapBox(moved, _targets, Host.SnapOptions());
        _guides = snap.Guides;
        return Matrix2D.Translation(delta.X + snap.Dx, delta.Y + snap.Dy);
    }

    private Matrix2D ScaleMatrix(KeyModifiers modifiers)
    {
        var frame = _frame!;
        var toLocal = frame.ToWorld.Invert();
        var (snapped, guides) = Snapping.SnapPoint(_current, _targets, Host.SnapOptions());
        _guides = guides;
        var p = toLocal.Transform(snapped);
        var fromCenter = modifiers.HasFlag(KeyModifiers.Alt);
        var local = frame.Local;
        var anchor = fromCenter
            ? local.Center
            : new Point2(local.X + ((1 - _handle.U) * local.Width), local.Y + ((1 - _handle.V) * local.Height));
        var grab = new Point2(local.X + (_handle.U * local.Width), local.Y + (_handle.V * local.Height));
        double Factor(double pointer, double handle, double origin) =>
            Math.Abs(handle - origin) < 1e-9 ? 1 : (pointer - origin) / (handle - origin);
        var sx = _handle.U == 0.5 ? 1 : Factor(p.X, grab.X, anchor.X);
        var sy = _handle.V == 0.5 ? 1 : Factor(p.Y, grab.Y, anchor.Y);
        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            var uniform = _handle.U == 0.5 ? Math.Abs(sy) : _handle.V == 0.5 ? Math.Abs(sx) : Math.Max(Math.Abs(sx), Math.Abs(sy));
            sx = Math.CopySign(uniform, _handle.U == 0.5 ? 1 : sx);
            sy = Math.CopySign(uniform, _handle.V == 0.5 ? 1 : sy);
        }

        sx = Math.Abs(sx) < 1e-3 ? Math.CopySign(1e-3, sx) : sx;
        sy = Math.Abs(sy) < 1e-3 ? Math.CopySign(1e-3, sy) : sy;
        return toLocal * Matrix2D.Scale(sx, sy, anchor) * frame.ToWorld;
    }

    private Matrix2D RotateMatrix(KeyModifiers modifiers)
    {
        var center = _frame!.Center;
        var angle = (Math.Atan2(_current.Y - center.Y, _current.X - center.X) - Math.Atan2(_start.Y - center.Y, _start.X - center.X)) * 180 / Math.PI;
        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            angle = Math.Round(angle / 15) * 15;
        }

        _guides = [];
        return Matrix2D.Rotation(angle, center);
    }

    public override void Released(CanvasPointer input) => Finish();

    public override void Finish()
    {
        var mode = _mode;
        _mode = Mode.None;
        _guides = [];
        if (mode == Mode.Marquee)
        {
            var area = Rect2.FromPoints(_start, _current);
            if (area.Width > 0 || area.Height > 0)
            {
                var found = SceneQuery.Marquee(Document, area).Select(Host.SelectableFor).Distinct().ToList();
                Host.SetSelection(_additive ? Host.Selection.Concat(found).Distinct() : found);
            }
        }
        else if (mode is Mode.Move or Mode.Scale or Mode.Rotate)
        {
            Host.Display.SetLive(null);
            _edit?.Commit(mode switch
            {
                Mode.Move => "Vec_Move",
                Mode.Scale => "Vec_Scale",
                _ => "Vec_Rotate",
            });
            _edit = null;
            Host.RefreshProperties();
        }

        Host.RedrawOverlay();
    }

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        if (key == Avalonia.Input.Key.Escape && _mode != Mode.None)
        {
            Deactivate();
            return true;
        }

        var step = modifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        (double X, double Y)? nudge = key switch
        {
            Avalonia.Input.Key.Left => (-step, 0),
            Avalonia.Input.Key.Right => (step, 0),
            Avalonia.Input.Key.Up => (0, -step),
            Avalonia.Input.Key.Down => (0, step),
            _ => null,
        };
        if (nudge is { } d && Host.Selection.Count > 0 && _mode == Mode.None)
        {
            SceneOperations.Translate(Document, Host.Selection.Where(n => !n.IsEffectivelyLocked), d.X, d.Y, "Vec_Move");
            Host.RefreshProperties();
            return true;
        }

        return false;
    }

    public override void Deactivate()
    {
        if (_mode is Mode.Move or Mode.Scale or Mode.Rotate)
        {
            _edit?.Revert();
            _edit = null;
            Host.Display.SetLive(null);
        }

        _mode = Mode.None;
        _guides = [];
        Host.RedrawOverlay();
    }

    public override void DrawOverlay(VectorOverlay overlay)
    {
        if (_mode == Mode.Marquee)
        {
            overlay.Marquee(Rect2.FromPoints(_start, _current));
        }

        overlay.Guides(_guides);
    }

    private (Mode Mode, (double U, double V) Handle) HitHandle(Point2 point)
    {
        if (Host.Frame() is not { } frame || Host.Selection.All(n => n.IsEffectivelyLocked))
        {
            return (Mode.None, default);
        }

        var zoom = Host.Display.Viewport.Zoom;
        foreach (var handle in SelectionFrame.Handles)
        {
            if (Point2.Distance(frame.World(handle.U, handle.V), point) * zoom <= HandleRadius)
            {
                return (Mode.Scale, handle);
            }
        }

        foreach (var corner in SelectionFrame.Handles.Where(h => h.U != 0.5 && h.V != 0.5))
        {
            var distance = Point2.Distance(frame.World(corner.U, corner.V), point) * zoom;
            var local = frame.ToWorld.Invert().Transform(point);
            if (distance <= RotateReach && !frame.Local.Contains(local))
            {
                return (Mode.Rotate, corner);
            }
        }

        return (Mode.None, default);
    }
}

/// <summary>Draws rectangles, ellipses, lines and polygons/stars. Shift constrains, Alt draws from the center.</summary>
public sealed class VectorShapeTool(VectorDocumentViewModel host, VectorToolKind kind) : VectorTool(host)
{
    private Point2? _start;
    private VectorShape? _preview;
    private IReadOnlyList<SnapGuide> _guides = [];

    public override bool IsWorking => _start is not null;

    public override void Pressed(CanvasPointer input)
    {
        if (input.IsRightButton)
        {
            return;
        }

        var (point, guides) = Host.Snap(At(input));
        _start = point;
        _guides = guides;
        _preview = null;
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (!isPressed || _start is not { } start)
        {
            return;
        }

        var (point, guides) = Host.Snap(At(input));
        _guides = guides;
        _preview = Build(start, point, input.Modifiers);
        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input)
    {
        if (_start is { } start)
        {
            var (point, _) = Host.Snap(At(input));
            if (Point2.Distance(start, point) * Host.Display.Viewport.Zoom >= 2 && Build(start, point, input.Modifiers) is { } shape)
            {
                Host.AddShape(shape);
            }
            else
            {
                Host.Say("Status_DragToDraw");
            }
        }

        Deactivate();
    }

    public override void Finish()
    {
        if (_preview is { } shape)
        {
            Host.AddShape(shape);
        }

        Deactivate();
    }

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        if (key == Avalonia.Input.Key.Escape && _start is not null)
        {
            Deactivate();
            return true;
        }

        return false;
    }

    public override void Deactivate()
    {
        _start = null;
        _preview = null;
        _guides = [];
        Host.RedrawOverlay();
    }

    public override void DrawOverlay(VectorOverlay overlay)
    {
        if (_preview is { } shape)
        {
            overlay.Preview(Document, shape);
            using var outline = SceneQuery.WorldPath(shape);
            overlay.Outline(outline);
        }

        overlay.Guides(_guides);
    }

    /// <summary>The shape between two document points: geometry at the origin, placement in the transform.</summary>
    public VectorShape? Build(Point2 start, Point2 end, KeyModifiers modifiers)
    {
        var constrain = modifiers.HasFlag(KeyModifiers.Shift);
        var fromCenter = modifiers.HasFlag(KeyModifiers.Alt);
        var style = Host.CurrentStyle;
        switch (kind)
        {
            case VectorToolKind.Line:
                var delta = end - start;
                if (constrain)
                {
                    var angle = Math.Round(Math.Atan2(delta.Y, delta.X) / (Math.PI / 4)) * (Math.PI / 4);
                    delta = new Point2(Math.Cos(angle), Math.Sin(angle)) * delta.Length;
                }

                return new VectorShape(Host.NewName(kind), new LineGeometry(new Point2(0, 0), delta), style with { Stroke = style.Stroke ?? StrokeStyle.Solid(RgbaColor.Black, 1) })
                {
                    Transform = Matrix2D.Translation(start.X, start.Y),
                };
            case VectorToolKind.Polygon:
                var radius = Point2.Distance(start, end);
                return radius <= 0 ? null : new VectorShape(Host.NewName(kind), new PolygonGeometry(Host.PolygonPoints, radius, Host.PolygonIsStar, Host.StarInnerRatio), style)
                {
                    Transform = Matrix2D.Translation(start.X, start.Y),
                };
            default:
                var w = end.X - start.X;
                var h = end.Y - start.Y;
                if (constrain)
                {
                    var side = Math.Max(Math.Abs(w), Math.Abs(h));
                    w = Math.CopySign(side, w);
                    h = Math.CopySign(side, h);
                }

                var rect = fromCenter
                    ? Rect2.FromPoints(start - new Point2(w, h), start + new Point2(w, h))
                    : Rect2.FromPoints(start, start + new Point2(w, h));
                if (rect.Width <= 0 || rect.Height <= 0)
                {
                    return null;
                }

                ShapeGeometry geometry = kind == VectorToolKind.Ellipse
                    ? new EllipseGeometry(rect.Width, rect.Height)
                    : new RectangleGeometry(rect.Width, rect.Height, Host.CornerRadius);
                return new VectorShape(Host.NewName(kind), geometry, style) { Transform = Matrix2D.Translation(rect.X, rect.Y) };
        }
    }
}
