using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>
/// Chooses, moves, scales and turns layers on the canvas. A click chooses the layer that is there; dragging moves it,
/// and the handles of the box scale it, keeping its proportions, and turn it. With an area selected, it moves those
/// pixels instead. Arrows nudge (Shift: 10 px).
/// </summary>
public sealed class MoveTool(RasterDocumentViewModel host) : RasterTool(host)
{
    /// <summary>In pixels of the screen.</summary>
    private const double Reach = 9;
    private const double TurnDistance = 28;
    private const double SnapReach = 6;
    private const double DragStart = 3;

    /// <summary>In degrees.</summary>
    private const double SnapAngle = 2;
    private const double StepAngle = 15;

    private const double LargestSide = 60_000;

    private Mode _mode;
    private (int X, int Y) _handle;
    private Point2 _start;
    private Point2 _last;
    private IReadOnlyList<RasterItem> _items = [];
    private LayerBox? _box;
    private Matrix2D _change = Matrix2D.Identity;
    private List<double> _columns = [];
    private List<double> _rows = [];
    private double? _column;
    private double? _row;
    private RasterLayer? _under;
    private StandardCursorType _cursor = StandardCursorType.SizeAll;

    private enum Mode
    {
        None,

        /// <summary>Pressed, and not yet known whether it is a click or a drag.</summary>
        Pressed,
        Pixels,
        Move,
        Scale,
        Turn,

        /// <summary>Released, and being done in the background.</summary>
        Dropping,
    }

    public override StandardCursorType Cursor => _cursor;

    private bool MovesPixels => Document.Selection is not null;

    /// <summary>The box to show handles on; null when there is nothing to see of what is chosen.</summary>
    private LayerBox? Box => MovesPixels || !Host.SelectedItems.Any(i => Document.Tree.IsShown(i)) ? null : Host.BoxOf(Host.SelectedItems);

    public override void Pressed(CanvasPointer input)
    {
        if (_mode == Mode.Dropping)
        {
            return;
        }

        _start = _last = new Point2(input.X, input.Y);
        _change = Matrix2D.Identity;
        if (MovesPixels)
        {
            _items = Host.MovableItems();
            _mode = _items.Count > 0 ? Mode.Pixels : Mode.None;
            return;
        }

        if (!Host.IsSelectionLocked && Box is { } box && GripAt(box, _start) is { } grip)
        {
            Begin(Host.ChangeableItems(), grip == (0, 0) ? Mode.Turn : Mode.Scale);
            _handle = grip;
            return;
        }

        _mode = Mode.Pressed;
    }

    private void Begin(IReadOnlyList<RasterItem> items, Mode mode)
    {
        _items = items;
        _box = Host.BoxOf(items);
        _mode = items.Count > 0 && _box is not null ? mode : Mode.None;
        if (items.Count > 0 && _box is null)
        {
            Host.Say("Status_LayerEmpty");
        }

        // The edges and the middle of the image and of the other layers.
        _columns = [0, Document.Width / 2.0, Document.Width];
        _rows = [0, Document.Height / 2.0, Document.Height];
        var moving = Document.Tree.Outermost(items).Layers().ToHashSet();
        foreach (var other in Document.Tree.Layers().Where(l => !moving.Contains(l) && Document.Tree.IsShown(l)).Select(Host.BoxOf).OfType<LayerBox>().Select(b => b.Bounds))
        {
            _columns.AddRange([other.Left, other.CenterX, other.Right]);
            _rows.AddRange([other.Top, other.CenterY, other.Bottom]);
        }
    }

    /// <summary>What a drag takes: what is chosen if it is there, or else the layer under the pointer, or else what is chosen again.</summary>
    private void BeginMove()
    {
        var inside = Box is { } box && box.Place.TryInvert(out var back) && box.Rect.Contains(back.Transform(_start));
        var hit = Host.LayerAt(_start.X, _start.Y, alsoLocked: false);
        var layers = Document.Tree.Layers().ToList();
        var chosen = Document.Tree.Outermost(Host.SelectedItems).Layers().ToList();
        if (hit is not null && !chosen.Contains(hit) && (Host.IsSelectionLocked || !inside || layers.IndexOf(hit) > chosen.Max(layers.IndexOf)))
        {
            Host.Select(hit);
        }

        Begin(Host.ChangeableItems(), Mode.Move);
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        var at = new Point2(input.X, input.Y);
        if (!isPressed || _mode is Mode.None or Mode.Dropping)
        {
            Hover(at);
            return;
        }

        if (_mode == Mode.Pressed)
        {
            if (Point2.Distance(at, _start) * Host.Viewport.Zoom < DragStart)
            {
                return;
            }

            BeginMove();
        }

        _last = at;
        (_column, _row, _under) = (null, null, null);
        var (snaps, shift) = (!input.Modifiers.HasFlag(KeyModifiers.Control), input.Modifiers.HasFlag(KeyModifiers.Shift));
        switch (_mode)
        {
            case Mode.Pixels:
                _change = Matrix2D.Translation(Math.Round(at.X - _start.X), Math.Round(at.Y - _start.Y));
                Host.RedrawOverlay();
                return;
            case Mode.Move:
                _change = Move(at - _start, snaps, shift);
                break;
            case Mode.Scale:
                _change = Scale(at, snaps, isFree: shift, fromCenter: input.Modifiers.HasFlag(KeyModifiers.Alt));
                break;
            case Mode.Turn:
                _change = Turn(at, snaps, inSteps: shift);
                break;
            default:
                return;
        }

        Host.Display.SetPreview(_items, LayerTransform.ToSkia(_change));
        Host.CursorText = Describe();
        Host.RedrawOverlay();
    }

    private string Describe()
    {
        var box = _box!.Value;
        if (_mode == Mode.Move)
        {
            return $"{_change.E:+0;-0;0}, {_change.F:+0;-0;0} px";
        }

        if (_mode == Mode.Turn)
        {
            return $"{Angle(box.Place.RotationDegrees + _change.RotationDegrees):0.#}°";
        }

        var corners = (box with { Place = box.Place * _change }).Corners;
        return $"{Point2.Distance(corners[0], corners[1]):0} × {Point2.Distance(corners[1], corners[2]):0} px";
    }

    private void Hover(Point2 at)
    {
        if (MovesPixels)
        {
            _cursor = StandardCursorType.SizeAll;
            return;
        }

        var grip = !Host.IsSelectionLocked && Box is { } box ? GripAt(box, at) : null;
        var under = grip is null ? Host.LayerAt(at.X, at.Y, alsoLocked: true) : null;
        _cursor = grip is { } g ? CursorFor(Box!.Value, g) : StandardCursorType.SizeAll;
        if (under != _under)
        {
            _under = under;
            Host.RedrawOverlay();
        }
    }

    private Matrix2D Move(Point2 by, bool snaps, bool isStraight)
    {
        if (isStraight)
        {
            by = Math.Abs(by.X) >= Math.Abs(by.Y) ? by with { Y = 0 } : by with { X = 0 };
        }

        var (dx, dy) = (Math.Round(by.X), Math.Round(by.Y));
        if (snaps)
        {
            var bounds = _box!.Value.Bounds;
            if (!isStraight || by.X != 0)
            {
                (dx, _column) = Snap(dx, [bounds.Left, bounds.CenterX, bounds.Right], _columns);
            }

            if (!isStraight || by.Y != 0)
            {
                (dy, _row) = Snap(dy, [bounds.Top, bounds.CenterY, bounds.Bottom], _rows);
            }
        }

        // Whole pixels keep it sharp.
        return Matrix2D.Translation(Math.Round(dx), Math.Round(dy));
    }

    /// <summary>The nearest move that lines up one of <paramref name="edges"/>, if it is near enough, and with what.</summary>
    private (double Move, double? Line) Snap(double move, double[] edges, List<double> lines)
    {
        var best = (from edge in edges from line in lines select (Move: line - edge, Line: line)).MinBy(c => Math.Abs(c.Move - move));
        return Math.Abs(best.Move - move) * Host.Viewport.Zoom <= SnapReach ? (best.Move, best.Line) : (move, null);
    }

    private Matrix2D Scale(Point2 at, bool snaps, bool isFree, bool fromCenter)
    {
        var box = _box!.Value;
        var (rect, place) = (box.Rect, box.Place);
        var handle = HandleOf(rect, _handle);
        var anchor = fromCenter ? rect.Center : HandleOf(rect, (-_handle.X, -_handle.Y));
        var grabbed = place.Transform(handle);
        var fixedAt = place.Transform(anchor);

        // The handle follows the pointer from where it was taken.
        var target = grabbed + (at - _start);
        if (!place.TryInvert(out var back))
        {
            return Matrix2D.Identity;
        }

        double scaleX, scaleY;
        var isUpright = LayerTransform.IsUpright(place);
        if (isFree)
        {
            if (snaps && isUpright)
            {
                (var x, _column) = _handle.X == 0 ? (0, null) : Snap(target.X - grabbed.X, [grabbed.X], _columns);
                (var y, _row) = _handle.Y == 0 ? (0, null) : Snap(target.Y - grabbed.Y, [grabbed.Y], _rows);
                target = new Point2(_handle.X == 0 ? target.X : grabbed.X + x, _handle.Y == 0 ? target.Y : grabbed.Y + y);
            }

            var local = back.Transform(target) - anchor;
            var from = handle - anchor;
            (scaleX, scaleY) = (_handle.X == 0 ? 1 : local.X / from.X, _handle.Y == 0 ? 1 : local.Y / from.Y);
        }
        else
        {
            var (arm, pull) = (grabbed - fixedAt, target - fixedAt);
            var scale = ((arm.X * pull.X) + (arm.Y * pull.Y)) / ((arm.X * arm.X) + (arm.Y * arm.Y));
            if (snaps && isUpright)
            {
                scale = SnapScale(scale, fixedAt, arm);
            }

            (scaleX, scaleY) = (scale, scale);
        }

        // The size it is seen at, side by side, stays between one pixel and what can be made. Upright, its width is whole.
        var (width, height) = (rect.Width * Math.Sqrt((place.A * place.A) + (place.B * place.B)), rect.Height * Math.Sqrt((place.C * place.C) + (place.D * place.D)));
        var (seenX, seenY) = (Math.Clamp(scaleX * width, 1, LargestSide), Math.Clamp(scaleY * height, 1, LargestSide));
        if (isFree)
        {
            (scaleX, scaleY) = (_handle.X == 0 ? 1 : Math.Round(seenX) / width, _handle.Y == 0 ? 1 : Math.Round(seenY) / height);
        }
        else
        {
            scaleX = scaleY = width >= height ? Math.Round(seenX) / width : Math.Round(seenY) / height;
        }

        // In the axes of the box, wherever it is turned to.
        return back * Matrix2D.Scale(scaleX, scaleY, anchor) * place;
    }

    /// <summary>The nearest scale that lines up the side or corner being dragged.</summary>
    private double SnapScale(double scale, Point2 fixedAt, Point2 arm)
    {
        var (best, distance) = (scale, SnapReach / Host.Viewport.Zoom);
        if (_handle.X != 0)
        {
            foreach (var line in _columns)
            {
                var (to, off) = ((line - fixedAt.X) / arm.X, Math.Abs(line - (fixedAt.X + (scale * arm.X))));
                if (to > 0 && off < distance)
                {
                    (best, distance, _column) = (to, off, line);
                }
            }
        }

        if (_handle.Y != 0)
        {
            foreach (var line in _rows)
            {
                var (to, off) = ((line - fixedAt.Y) / arm.Y, Math.Abs(line - (fixedAt.Y + (scale * arm.Y))));
                if (to > 0 && off < distance)
                {
                    (best, distance, _column, _row) = (to, off, null, line);
                }
            }
        }

        return best;
    }

    private Matrix2D Turn(Point2 at, bool snaps, bool inSteps)
    {
        var box = _box!.Value;
        var center = box.Center;
        var (from, to) = (_start - center, at - center);
        var now = box.Place.RotationDegrees;
        var angle = now + ((Math.Atan2(to.Y, to.X) - Math.Atan2(from.Y, from.X)) * 180 / Math.PI);
        var quarter = Math.Round(angle / 90) * 90;
        if (inSteps)
        {
            angle = Math.Round(angle / StepAngle) * StepAngle;
        }
        else if (snaps && Math.Abs(angle - quarter) < SnapAngle)
        {
            angle = quarter;
        }
        else
        {
            angle = Math.Round(angle, 1);
        }

        var turn = Matrix2D.Rotation(angle - now, center);
        if (angle != quarter)
        {
            return turn;
        }

        // A straight layer ends on whole pixels, or it would be a little blurred.
        var bounds = (box with { Place = box.Place * turn }).Bounds;
        var sameParity = Math.Abs(bounds.Width - Math.Round(bounds.Width)) < 1e-6;
        return sameParity ? turn * Matrix2D.Translation(Math.Truncate(bounds.X + 1e-6) - bounds.X, Math.Truncate(bounds.Y + 1e-6) - bounds.Y) : turn;
    }

    /// <summary>Between -180 and 180.</summary>
    private static double Angle(double degrees) => degrees - (Math.Round(degrees / 360) * 360);

    public override void Released(CanvasPointer input)
    {
        var (mode, change) = (_mode, _change);
        if (mode is Mode.None or Mode.Dropping)
        {
            return;
        }

        if (mode == Mode.Pressed)
        {
            _mode = Mode.None;
            Choose(input);
            return;
        }

        _mode = Mode.Dropping;
        _ = DropAsync(mode, change);
    }

    private void Choose(CanvasPointer input)
    {
        if (Host.LayerAt(input.X, input.Y, alsoLocked: true) is not { } hit)
        {
            Host.Say("Status_NoLayerThere");
        }
        else if ((input.Modifiers & (KeyModifiers.Control | KeyModifiers.Shift)) == 0)
        {
            Host.Select(hit);
        }
        else
        {
            Host.Select(Host.SelectedItems.Contains(hit) ? [.. Host.SelectedItems.Where(i => i != hit)] : [.. Host.SelectedItems, hit]);
        }

        Host.RedrawOverlay();
    }

    /// <summary>What was dragged is seen where it was left until it is really there.</summary>
    private async Task DropAsync(Mode mode, Matrix2D change)
    {
        try
        {
            if (mode is Mode.Move or Mode.Pixels)
            {
                await Host.MoveContentAsync(_items, (int)change.E, (int)change.F);
            }
            else
            {
                await Host.TransformItemsAsync(_items, change, mode == Mode.Turn ? "Doc_RotateLayer" : "Doc_ResizeLayer", shows: false);
            }
        }
        finally
        {
            Stop();
        }
    }

    private void Stop()
    {
        _mode = Mode.None;
        _change = Matrix2D.Identity;
        (_column, _row, _under) = (null, null, null);
        Host.Display.SetPreview([], SKMatrix.Identity);
        Host.RedrawOverlay();
    }

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        if (key == Avalonia.Input.Key.Escape && _mode is not (Mode.None or Mode.Dropping))
        {
            Stop();
            return true;
        }

        var step = modifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        (int X, int Y)? delta = key switch
        {
            Avalonia.Input.Key.Left => (-step, 0),
            Avalonia.Input.Key.Right => (step, 0),
            Avalonia.Input.Key.Up => (0, -step),
            Avalonia.Input.Key.Down => (0, step),
            _ => null,
        };
        if (delta is not { } d || _mode != Mode.None || Host.MovableItems() is not { Count: > 0 } items)
        {
            return false;
        }

        _ = Host.MoveContentAsync(items, d.X, d.Y, isNudge: true);
        return true;
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (MovesPixels)
        {
            if (_mode == Mode.Pixels && Host.SelectionPath is { } path)
            {
                overlay.Outline(path, (float)_change.E, (float)_change.F);
            }

            return;
        }

        if (_under is not null && !Host.SelectedItems.Contains(_under) && Host.BoxOf(_under) is { } under)
        {
            overlay.TransformBox(under.Corners, [], null);
        }

        if ((_mode is Mode.None or Mode.Pressed ? Box : _box) is not { } box)
        {
            return;
        }

        box = box with { Place = box.Place * _change };
        var canChange = !Host.IsSelectionLocked && _mode is not (Mode.Move or Mode.Dropping);
        overlay.TransformBox(box.Corners, canChange ? [.. Handles.Where(h => Fits(box, h)).Select(h => box.Place.Transform(HandleOf(box.Rect, h)))] : [], canChange ? TurnHandle(box) : null);
        if (_column is not null || _row is not null)
        {
            overlay.Guides(_column is { } x ? [x] : [], _row is { } y ? [y] : []);
        }
    }

    public override void PointerLeft() => _under = null;

    public override void Deactivate()
    {
        if (_mode != Mode.Dropping)
        {
            Stop();
        }
    }

    private static readonly (int X, int Y)[] Handles = [(-1, -1), (1, -1), (1, 1), (-1, 1), (0, -1), (1, 0), (0, 1), (-1, 0)];

    private static Point2 HandleOf(Rect2 rect, (int X, int Y) handle) =>
        new(rect.CenterX + (handle.X * rect.Width / 2), rect.CenterY + (handle.Y * rect.Height / 2));

    /// <summary>On a small box only the corners fit, so that it can still be taken to move it.</summary>
    private bool Fits(LayerBox box, (int X, int Y) handle)
    {
        const double Least = 44;
        var corners = box.Corners;
        var side = handle.X == 0 ? Point2.Distance(corners[0], corners[1]) : Point2.Distance(corners[1], corners[2]);
        return (handle.X != 0 && handle.Y != 0) || side * Host.Viewport.Zoom >= Least;
    }

    /// <summary>Outside the box, over the middle of its top side; below it when there is no room in the view.</summary>
    private Point2 TurnHandle(LayerBox box)
    {
        var corners = box.Corners;
        var (top, bottom) = (Point2.Lerp(corners[0], corners[1], 0.5), Point2.Lerp(corners[3], corners[2], 0.5));
        var up = top - bottom;
        var out1 = up.Length < 1e-6 ? new Point2(0, -1) : up * (1 / up.Length);
        var above = top + (out1 * (TurnDistance / Host.Viewport.Zoom));
        var (sx, sy) = Host.Viewport.ToScreen(above.X, above.Y);
        var (width, height) = Host.Display.ViewSize;
        return width > 0 && (sx < Reach || sy < Reach || sx > width - Reach || sy > height - Reach) ? top - (out1 * (TurnDistance / Host.Viewport.Zoom)) : above;
    }

    /// <summary>The handle at a point, (0, 0) for the one that turns; null when there is none.</summary>
    private (int X, int Y)? GripAt(LayerBox box, Point2 at)
    {
        var reach = Reach / Host.Viewport.Zoom;
        if (Point2.Distance(at, TurnHandle(box)) <= reach)
        {
            return (0, 0);
        }

        var near = Handles.Where(h => Fits(box, h)).Select(h => (Handle: h, Distance: Point2.Distance(at, box.Place.Transform(HandleOf(box.Rect, h))))).MinBy(h => h.Distance);
        return near.Distance <= reach ? near.Handle : null;
    }

    private static StandardCursorType CursorFor(LayerBox box, (int X, int Y) handle)
    {
        if (handle == (0, 0))
        {
            return StandardCursorType.Hand;
        }

        var arm = box.Place.Transform(HandleOf(box.Rect, handle)) - box.Center;
        var direction = (int)Math.Round(((Math.Atan2(arm.Y, arm.X) * 180 / Math.PI) + 360) / 45) % 4;
        if (handle.X != 0 && handle.Y != 0 && LayerTransform.IsUpright(box.Place))
        {
            direction = handle.X == handle.Y ? 1 : 3;
        }

        return direction switch
        {
            0 => StandardCursorType.SizeWestEast,
            1 => StandardCursorType.TopLeftCorner,
            2 => StandardCursorType.SizeNorthSouth,
            _ => StandardCursorType.TopRightCorner,
        };
    }
}
