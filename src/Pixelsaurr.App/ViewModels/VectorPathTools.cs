using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;

namespace Pixelsaurr.App.ViewModels;

/// <summary>
/// Bézier pen: a click adds a corner node, a click-drag adds a smooth node and pulls its handles; clicking the first
/// node closes the path. Enter, Escape, a double click or switching tools finishes it (one undo step for the path);
/// Backspace removes the last node.
/// </summary>
public sealed class PenTool(VectorDocumentViewModel host) : VectorTool(host)
{
    private const double CloseReach = 7;
    private readonly List<PathNode> _nodes = [];
    private bool _dragging;
    private bool _closing;
    private Point2? _hover;

    public override bool IsWorking => _nodes.Count > 0;

    /// <summary>Takes back the last node.</summary>
    public override void StepBack()
    {
        _nodes.RemoveAt(_nodes.Count - 1);
        _dragging = _closing = false;
        Host.RedrawOverlay();
    }

    public IReadOnlyList<PathNode> Nodes => _nodes;

    public override StandardCursorType CursorAt(Point2 point) => StandardCursorType.Cross;

    public override void Pressed(CanvasPointer input)
    {
        if (input.IsRightButton)
        {
            return;
        }

        var point = Host.Snap(At(input)).Point;
        if (input.ClickCount >= 2 && _nodes.Count >= 2)
        {
            Finish(closed: false);
            return;
        }

        if (_nodes.Count >= 2 && Point2.Distance(_nodes[0].Anchor, point) * Host.Display.Viewport.Zoom <= CloseReach)
        {
            _closing = true;
            _dragging = true;
            return;
        }

        _nodes.Add(PathNode.Corner(point));
        _dragging = true;
        Host.RedrawOverlay();
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        var point = At(input);
        _hover = point;
        if (isPressed && _dragging && _nodes.Count > 0)
        {
            var index = _closing ? 0 : _nodes.Count - 1;
            var node = _nodes[index];
            if (Point2.Distance(node.Anchor, point) * Host.Display.Viewport.Zoom > 2)
            {
                _nodes[index] = PathEditing.PullHandles(node, point);
            }
        }

        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input)
    {
        _dragging = false;
        if (_closing)
        {
            _closing = false;
            Finish(closed: true);
        }
    }

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        if (_nodes.Count == 0)
        {
            return false;
        }

        switch (key)
        {
            case Avalonia.Input.Key.Enter or Avalonia.Input.Key.Escape:
                Finish(closed: false);
                return true;
            case Avalonia.Input.Key.Back or Avalonia.Input.Key.Delete:
                StepBack();
                return true;
            default:
                return false;
        }
    }

    public override void Deactivate() => Finish(closed: false);

    public override void Finish() => Finish(closed: false);

    /// <summary>Adds the path (two nodes or more) to the active layer and starts a new one.</summary>
    public void Finish(bool closed)
    {
        if (_nodes.Count >= 2)
        {
            var nodes = _nodes.ToList();
            var geometry = new PathGeometry([new PathFigure(nodes, closed && nodes.Count >= 3)]);
            Host.AddPath(geometry, VectorToolKind.Pen, closed);
        }

        _nodes.Clear();
        _dragging = _closing = false;
        Host.RedrawOverlay();
    }

    public override void DrawOverlay(VectorOverlay overlay)
    {
        if (_nodes.Count == 0)
        {
            return;
        }

        var preview = new List<PathNode>(_nodes);
        if (!_dragging && _hover is { } hover)
        {
            preview.Add(PathNode.Corner(hover));
        }

        if (preview.Count >= 2)
        {
            var shape = new VectorShape("pen", new PathGeometry([new PathFigure(preview, false)]), Host.CurrentStyle with { Fill = null, Stroke = Host.CurrentStyle.Stroke ?? StrokeStyle.Solid(RgbaColor.Black, 1) });
            overlay.Preview(Document, shape);
            using var outline = SceneQuery.WorldPath(shape);
            overlay.Outline(outline);
        }

        overlay.Nodes(_nodes.Select((n, i) => (n.Anchor, n.HasIn ? n.In : (Point2?)null, n.HasOut ? n.Out : (Point2?)null, i == 0)).ToList());
    }
}

/// <summary>
/// Direct selection: edits the nodes of one shape. Click a node (Shift adds), drag nodes or handles, Alt-drag an
/// anchor to pull new smooth handles, Alt-click toggles corner/smooth, double-click a segment inserts a node, Delete
/// removes the selected nodes. A primitive (rectangle, ellipse…) turns into a path the first time a node is dragged,
/// in the same undo step. Every drag is one undo step.
/// </summary>
public sealed class DirectSelectTool(VectorDocumentViewModel host) : VectorTool(host)
{
    private const double Reach = 6;
    private readonly HashSet<NodeRef> _selected = [];
    private SceneEdit? _edit;
    private PathGeometry? _startGeometry;
    private (NodeRef Node, NodePart Part)? _grab;
    private bool _pull;
    private Point2 _start;

    public IReadOnlyCollection<NodeRef> SelectedNodes => _selected;

    public override bool IsWorking => _edit is not null;

    /// <summary>The shape whose nodes are shown: the only selected shape.</summary>
    public VectorShape? Target => Host.Selection is [VectorShape { Geometry: not ImageGeometry } shape] && !shape.IsEffectivelyLocked ? shape : null;

    private PathGeometry? TargetPath => Target is { } shape ? BooleanOps.ToPathGeometry(shape.Geometry) : null;

    private double Tolerance => Reach / Host.Display.Viewport.Zoom;

    private static Point2 ToLocal(VectorShape shape, Point2 world) => shape.WorldTransform.Invert().Transform(world);

    public override StandardCursorType CursorAt(Point2 point) =>
        Target is { } shape && HitNode(shape, point) is not null ? StandardCursorType.Hand : StandardCursorType.Arrow;

    private (NodeRef Node, NodePart Part)? HitNode(VectorShape shape, Point2 world)
    {
        if (TargetPath is not { } path)
        {
            return null;
        }

        var matrix = shape.WorldTransform;
        (NodeRef, NodePart)? best = null;
        var bestDistance = Tolerance;
        foreach (var at in PathEditing.AllNodes(path))
        {
            var node = PathEditing.Get(path, at);
            foreach (var (part, point, show) in new[] { (NodePart.Anchor, node.Anchor, true), (NodePart.In, node.In, node.HasIn), (NodePart.Out, node.Out, node.HasOut) })
            {
                var distance = Point2.Distance(matrix.Transform(point), world);
                if (show && distance <= bestDistance)
                {
                    (best, bestDistance) = ((at, part), distance);
                }
            }
        }

        return best;
    }

    public override void Pressed(CanvasPointer input)
    {
        if (input.IsRightButton)
        {
            return;
        }

        _start = At(input);
        if (Target is { } shape)
        {
            if (HitNode(shape, _start) is { } hit)
            {
                PressNode(shape, hit, input.Modifiers);
                return;
            }

            if (input.ClickCount >= 2 && TargetPath is { } path && PathEditing.Nearest(path, ToLocal(shape, _start)) is { } near
                && near.Distance * shape.WorldTransform.UniformScale <= Tolerance)
            {
                var edit = new SceneEdit(Document, [shape]);
                var (inserted, at) = PathEditing.Insert(path, near.Figure, near.Segment, near.T);
                shape.Geometry = inserted;
                edit.Commit("Vec_AddNode");
                _selected.Clear();
                _selected.Add(at);
                Host.RedrawOverlay();
                return;
            }
        }

        var hitShape = SceneQuery.HitTest(Document, _start, Tolerance);
        _selected.Clear();
        Host.SetSelection(hitShape is null ? [] : [hitShape]);
        Host.RedrawOverlay();
    }

    private void PressNode(VectorShape shape, (NodeRef Node, NodePart Part) hit, KeyModifiers modifiers)
    {
        var path = TargetPath!;
        if (hit.Part == NodePart.Anchor)
        {
            if (modifiers.HasFlag(KeyModifiers.Shift))
            {
                if (!_selected.Remove(hit.Node))
                {
                    _selected.Add(hit.Node);
                }

                Host.RedrawOverlay();
                return;
            }

            if (!_selected.Contains(hit.Node))
            {
                _selected.Clear();
                _selected.Add(hit.Node);
            }
        }

        _pull = hit.Part == NodePart.Anchor && modifiers.HasFlag(KeyModifiers.Alt);
        _grab = hit;
        _edit = new SceneEdit(Document, [shape]);
        _startGeometry = path;
        Host.Display.SetLive(new HashSet<VectorNode> { shape });
        Host.RedrawOverlay();
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (!isPressed || _grab is not { } grab || Target is not { } shape || _startGeometry is not { } path)
        {
            return;
        }

        var world = At(input);
        var local = ToLocal(shape, world);
        var startLocal = ToLocal(shape, _start);
        if (_pull)
        {
            shape.Geometry = PathEditing.Replace(path, grab.Node, PathEditing.PullHandles(PathEditing.Get(path, grab.Node), local));
        }
        else if (grab.Part == NodePart.Anchor)
        {
            var anchorWorld = shape.WorldTransform.Transform(PathEditing.Get(path, grab.Node).Anchor);
            var snapped = Host.Snap(anchorWorld + (world - _start)).Point;
            var delta = ToLocal(shape, snapped) - PathEditing.Get(path, grab.Node).Anchor;
            if (input.Modifiers.HasFlag(KeyModifiers.Shift))
            {
                var raw = local - startLocal;
                delta = Math.Abs(raw.X) >= Math.Abs(raw.Y) ? raw with { Y = 0 } : raw with { X = 0 };
            }

            shape.Geometry = PathEditing.MoveAnchors(path, _selected, delta);
        }
        else
        {
            shape.Geometry = PathEditing.MoveHandle(path, grab.Node, grab.Part, local, input.Modifiers.HasFlag(KeyModifiers.Alt));
        }

        Host.Display.InvalidateLive();
        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input)
    {
        if (_grab is { } grab && _edit is { } edit)
        {
            Host.Display.SetLive(null);
            var moved = Point2.Distance(At(input), _start) * Host.Display.Viewport.Zoom >= 1;
            if (!moved && _pull && Target is { } shape && _startGeometry is { } path)
            {
                shape.Geometry = PathEditing.ToggleSmooth(path, grab.Node);
                moved = true;
            }

            if (moved)
            {
                edit.Commit(_pull ? "Vec_ConvertNode" : "Vec_EditNodes");
            }
            else
            {
                edit.Revert();
            }

            Host.RefreshProperties();
        }

        Forget();
    }

    public override void Finish()
    {
        if (_edit is { } edit)
        {
            Host.Display.SetLive(null);
            edit.Commit(_pull ? "Vec_ConvertNode" : "Vec_EditNodes");
            Host.RefreshProperties();
        }

        Forget();
    }

    private void Forget()
    {
        _grab = null;
        _edit = null;
        _startGeometry = null;
        _pull = false;
        Host.RedrawOverlay();
    }

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        if (key == Avalonia.Input.Key.Escape && _edit is not null)
        {
            Deactivate();
            return true;
        }

        var step = modifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        Point2? nudge = key switch
        {
            Avalonia.Input.Key.Left => new Point2(-step, 0),
            Avalonia.Input.Key.Right => new Point2(step, 0),
            Avalonia.Input.Key.Up => new Point2(0, -step),
            Avalonia.Input.Key.Down => new Point2(0, step),
            _ => null,
        };
        if (nudge is { } d && _selected.Count > 0 && Target is { } shape && TargetPath is { } path)
        {
            var edit = new SceneEdit(Document, [shape]);
            var origin = shape.WorldTransform.Invert().Transform(new Point2(0, 0));
            shape.Geometry = PathEditing.MoveAnchors(path, _selected, shape.WorldTransform.Invert().Transform(d) - origin);
            edit.Commit("Vec_EditNodes");
            Host.RedrawOverlay();
            return true;
        }

        return false;
    }

    /// <summary>Delete with nodes selected removes the nodes (the shape too if nothing is left).</summary>
    public bool DeleteSelectedNodes()
    {
        if (_selected.Count == 0 || Target is not { } shape || TargetPath is not { } path)
        {
            return false;
        }

        var remaining = PathEditing.Delete(path, _selected);
        _selected.Clear();
        if (remaining is null)
        {
            SceneOperations.Delete(Document, [shape], "Vec_DeleteNodes");
            Host.SetSelection([]);
        }
        else
        {
            var edit = new SceneEdit(Document, [shape]);
            shape.Geometry = remaining;
            edit.Commit("Vec_DeleteNodes");
        }

        Host.RedrawOverlay();
        return true;
    }

    /// <summary>Toggles corner/smooth on the selected nodes (one undo step).</summary>
    public bool ToggleSelectedNodes()
    {
        if (_selected.Count == 0 || Target is not { } shape || TargetPath is not { } path)
        {
            return false;
        }

        var edit = new SceneEdit(Document, [shape]);
        shape.Geometry = _selected.Aggregate(path, PathEditing.ToggleSmooth);
        edit.Commit("Vec_ConvertNode");
        Host.RedrawOverlay();
        return true;
    }

    public void SelectNodes(IEnumerable<NodeRef> nodes)
    {
        _selected.Clear();
        _selected.UnionWith(nodes);
        Host.RedrawOverlay();
    }

    public override void Deactivate()
    {
        if (_edit is not null)
        {
            _edit.Revert();
            Host.Display.SetLive(null);
        }

        Forget();
    }

    /// <summary>The selection changed: node addresses of another shape mean nothing.</summary>
    public void ClearNodes() => _selected.Clear();

    public override void DrawOverlay(VectorOverlay overlay)
    {
        if (Target is not { } shape || TargetPath is not { } path)
        {
            return;
        }

        var matrix = shape.WorldTransform;
        overlay.Nodes(PathEditing.AllNodes(path).Select(at =>
        {
            var n = PathEditing.Get(path, at);
            return (matrix.Transform(n.Anchor), n.HasIn ? matrix.Transform(n.In) : (Point2?)null, n.HasOut ? matrix.Transform(n.Out) : (Point2?)null, _selected.Contains(at));
        }).ToList());
    }
}

/// <summary>Freehand pencil: the stroke is fitted with smooth Bézier curves on release; ending near the start closes it.</summary>
public sealed class PencilTool(VectorDocumentViewModel host) : VectorTool(host)
{
    private const double CloseReach = 8;
    private readonly List<Point2> _points = [];

    public override bool IsWorking => _points.Count > 0;

    public override void Pressed(CanvasPointer input)
    {
        if (!input.IsRightButton)
        {
            _points.Clear();
            _points.Add(At(input));
        }
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (isPressed && _points.Count > 0)
        {
            _points.Add(At(input));
            Host.RedrawOverlay();
        }
    }

    public override void Released(CanvasPointer input)
    {
        if (_points.Count > 0)
        {
            _points.Add(At(input));
            Finish();
        }
    }

    public override void Finish()
    {
        if (_points.Count > 0 && !Host.AddPencilStroke(_points))
        {
            Host.Say("Status_DragToDraw");
        }

        Deactivate();
    }

    /// <summary>Whether a stroke ending at <paramref name="end"/> closes on its start (screen distance).</summary>
    public static bool Closes(IReadOnlyList<Point2> points, double zoom) =>
        points.Count > 10 && Point2.Distance(points[0], points[^1]) * zoom <= CloseReach;

    public override void Deactivate()
    {
        _points.Clear();
        Host.RedrawOverlay();
    }

    public override void DrawOverlay(VectorOverlay overlay)
    {
        if (_points.Count < 2)
        {
            return;
        }

        using var path = new SkiaSharp.SKPath();
        path.AddPoly(_points.Select(p => p.ToSkia()).ToArray(), close: false);
        overlay.Outline(path, VectorOverlay.Accent, 1.5f);
    }
}

/// <summary>Text: a click on empty canvas places new text, a click on a text object edits it (both through the text dialog).</summary>
public sealed class VectorTextTool(VectorDocumentViewModel host) : VectorTool(host)
{
    public override StandardCursorType CursorAt(Point2 point) => StandardCursorType.Ibeam;

    public override void Pressed(CanvasPointer input)
    {
        if (input.IsRightButton)
        {
            return;
        }

        var point = At(input);
        var hit = SceneQuery.HitTest(Document, point, VectorDocumentViewModel.HitTolerancePixels / Host.Display.Viewport.Zoom);
        _ = hit is { Geometry: TextGeometry } text ? Host.EditTextAsync(text) : Host.PlaceTextAsync(point);
    }
}
