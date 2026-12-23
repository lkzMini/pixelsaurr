using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

public enum RasterToolKind
{
    Move,
    RectangleSelect,
    EllipseSelect,
    Lasso,
    Wand,
    Brush,
    Eraser,
    Spot,
    Clone,
    Hide,
    Fill,
    Eyedropper,
    Text,
    Crop,
    Straighten,
    Shape,
}

public enum ShapeKind
{
    Rectangle,
    Ellipse,
    Line,
}

/// <summary>A tool of the raster editor. The document view model forwards canvas input to the active tool.</summary>
public abstract class RasterTool(RasterDocumentViewModel host)
{
    protected RasterDocumentViewModel Host { get; } = host;

    protected RasterDocument Document => Host.Raster;

    public virtual StandardCursorType Cursor => StandardCursorType.Cross;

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

    public virtual void DrawOverlay(RasterOverlay overlay)
    {
    }

    public virtual void PointerLeft()
    {
    }

    /// <summary>The user picked this tool.</summary>
    public virtual void Activate()
    {
    }

    /// <summary>The user switched to another tool: drop any unfinished interaction.</summary>
    public virtual void Deactivate()
    {
    }

    /// <summary>Something else is about to change the document: record what is already painted.</summary>
    public virtual void Finish()
    {
    }

    /// <summary>Undo or redo in the middle of a drag: what the drag was working on may be gone.</summary>
    public virtual void Interrupt() => Deactivate();

    protected static (double X, double Y) Constrain(double x0, double y0, double x1, double y1, double? ratio)
    {
        if (ratio is not { } r || r <= 0)
        {
            return (x1, y1);
        }

        var (w, h) = (Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (w / r > h)
        {
            h = w / r;
        }
        else
        {
            w = h * r;
        }

        return (x0 + (Math.Sign(x1 - x0 + 1e-9) * w), y0 + (Math.Sign(y1 - y0 + 1e-9) * h));
    }
}

/// <summary>Rectangle, ellipse and lasso selection. Shift adds, Alt subtracts, Shift+Alt intersects; the options bar can fix one of them.</summary>
public sealed class SelectionTool(RasterDocumentViewModel host, RasterToolKind kind) : RasterTool(host)
{
    private readonly List<SKPoint> _lasso = [];
    private (double X, double Y)? _start;
    private (double X, double Y) _end;
    private SelectionMode _mode;
    private bool _square;
    private bool _shiftChoosesMode;

    public override void Pressed(CanvasPointer input)
    {
        _start = (input.X, input.Y);
        _end = _start.Value;
        _mode = Host.SelectionModeFor(input.Modifiers);
        _shiftChoosesMode = input.Modifiers.HasFlag(KeyModifiers.Shift);
        _lasso.Clear();
        _lasso.Add(new SKPoint((float)input.X, (float)input.Y));
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (_start is null || !isPressed)
        {
            return;
        }

        _end = (input.X, input.Y);
        _square = !_shiftChoosesMode && input.Modifiers.HasFlag(KeyModifiers.Shift);
        _lasso.Add(new SKPoint((float)input.X, (float)input.Y));
        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input)
    {
        if (_start is not { } start)
        {
            return;
        }

        _start = null;
        var shape = Shape(start);
        if (shape.IsEmpty || shape.Bounds.Width * Host.Viewport.Zoom < 2 && shape.Bounds.Height * Host.Viewport.Zoom < 2)
        {
            if (_mode == SelectionMode.Replace && Document.Selection is not null)
            {
                Host.SetSelection(null, "Doc_Deselect");
            }
            else
            {
                Host.Say("Status_DragToSelect");
            }

            Host.RedrawOverlay();
            return;
        }

        _ = Host.SelectShapeAsync(shape, _mode);
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_start is { } start)
        {
            using var shape = Shape(start);
            overlay.Outline(shape);
        }
    }

    public override void Deactivate() => _start = null;

    private SKPath Shape((double X, double Y) start)
    {
        if (kind == RasterToolKind.Lasso)
        {
            return Selections.Polygon(_lasso);
        }

        var (x1, y1) = Constrain(start.X, start.Y, _end.X, _end.Y, _square ? 1 : null);
        var (sx, sy, ex, ey) = kind == RasterToolKind.EllipseSelect
            ? (start.X, start.Y, x1, y1)
            : (Math.Round(start.X), Math.Round(start.Y), Math.Round(x1), Math.Round(y1));
        return kind == RasterToolKind.EllipseSelect ? Selections.Ellipse(sx, sy, ex, ey) : Selections.Rectangle(sx, sy, ex, ey);
    }
}

/// <summary>Magic wand: a click selects what has a similar colour in the picture as it looks.</summary>
public sealed class WandTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private readonly List<SKPoint> _points = [];
    private SelectionMode _mode;
    private (double X, double Y)? _pointer;

    /// <summary>What is being painted over the mark of the background, as it is now.</summary>
    public MarkStroke? Stroke => _points.Count == 0 ? null : new MarkStroke(PathOf(_points), Host.BrushSize, _mode == SelectionMode.Add);

    public override void Pressed(CanvasPointer input)
    {
        var mode = Host.SelectionModeFor(input.Modifiers);
        if (!Host.CorrectsWithBrush || mode is not (SelectionMode.Add or SelectionMode.Subtract))
        {
            _ = Host.SelectColorAsync((int)Math.Floor(input.X), (int)Math.Floor(input.Y), mode);
            return;
        }

        Finish();
        _mode = mode;
        _points.Add(new SKPoint((float)input.X, (float)input.Y));
        Paint(input);
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        _pointer = (input.X, input.Y);
        if (_points.Count > 0 && isPressed)
        {
            Paint(input);
        }
        else if (Host.CorrectsWithBrush)
        {
            Host.RedrawOverlay();
        }
    }

    public override void Released(CanvasPointer input) => Finish();

    public override void Finish()
    {
        if (Stroke is { } stroke)
        {
            _points.Clear();
            _ = Host.BrushBackgroundAsync(stroke);
        }
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (Host.CorrectsWithBrush && _pointer is { } p)
        {
            overlay.BrushOutline(p.X, p.Y, Host.BrushSize);
        }
    }

    public override void PointerLeft() => _pointer = null;

    public override void Deactivate()
    {
        _points.Clear();
        _pointer = null;
    }

    // A click without moving also leaves a dot, which takes a line with some length.
    private void Paint(CanvasPointer input)
    {
        _points.Add(new SKPoint((float)input.X + 0.01f, (float)input.Y));
        Host.RedrawOverlay();
    }

    private static SKPath PathOf(List<SKPoint> points)
    {
        var path = new SKPath();
        path.AddPoly([.. points], close: false);
        return path;
    }
}

/// <summary>Brush and eraser: dabs along the pointer path into one undo step per stroke. Shift+click draws a straight line.</summary>
public sealed class BrushTool(RasterDocumentViewModel host, bool erase) : RasterTool(host), IDisposable
{
    private PaintStroke? _stroke;
    private PixelEditRecorder? _recorder;
    private (double X, double Y)? _pointer;
    private (double X, double Y)? _lastEnd;

    public override void Pressed(CanvasPointer input)
    {
        if (Host.PaintableLayer() is not { } layer)
        {
            return;
        }

        Finish();
        Host.WarnNothingWillShow(input.X, input.Y);
        _recorder = new PixelEditRecorder(Document, layer);
        _stroke = new PaintStroke(_recorder, Document.Selection, erase ? SKColors.Black : Host.ForegroundSk, Host.BrushOpacity / 100, erase);
        if (input.Modifiers.HasFlag(KeyModifiers.Shift) && _lastEnd is { } from)
        {
            Paint(from.X, from.Y);
        }

        Paint(input.X, input.Y);
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        _pointer = (input.X, input.Y);
        if (_stroke is not null && isPressed)
        {
            Paint(input.X, input.Y);
        }

        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input) => Finish();

    public override void Finish()
    {
        if (_stroke is null || _recorder is null)
        {
            return;
        }

        _stroke.Dispose();
        _stroke = null;
        Host.Record(_recorder.Finish(erase ? "Doc_Erase" : "Doc_Paint"));
        _recorder = null;
    }

    public override void Interrupt() => Finish();

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_pointer is { } p)
        {
            overlay.BrushOutline(p.X, p.Y, Host.BrushSize);
        }
    }

    public override void Deactivate()
    {
        Finish();
        _pointer = null;
        _lastEnd = null;
    }

    public override void PointerLeft() => _pointer = null;

    public void Dispose() => _stroke?.Dispose();

    private void Paint(double x, double y)
    {
        _lastEnd = (x, y);
        var rect = _stroke!.LineTo(x, y, Host.BrushSize, Host.BrushHardness / 100);
        if (!rect.IsEmpty)
        {
            Document.NotifyPixelsChanged(_recorder!.Layer, rect);
        }
    }
}

/// <summary>Removes what is painted over, when the button is released.</summary>
public sealed class SpotTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private readonly List<SKPoint> _path = [];
    private (double X, double Y)? _pointer;

    public override void Pressed(CanvasPointer input)
    {
        _path.Clear();
        if (Host.PaintableLayer() is not null)
        {
            Host.WarnNothingWillShow(input.X, input.Y);
            _path.Add(new SKPoint((float)input.X, (float)input.Y));
            Host.RedrawOverlay();
        }
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        _pointer = (input.X, input.Y);
        if (isPressed && _path.Count > 0)
        {
            _path.Add(new SKPoint((float)input.X, (float)input.Y));
        }

        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input)
    {
        if (_path.Count > 0)
        {
            _ = Host.HealAsync([.. _path]);
            _path.Clear();
            Host.RedrawOverlay();
        }
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_path.Count > 0)
        {
            using var path = new SKPath();
            path.AddPoly(_path.Count == 1 ? [_path[0], _path[0]] : [.. _path], close: false);
            overlay.Shape(path, new SKColor(0xFF, 0x3B, 0x30), 0.45, SKPaintStyle.Stroke, (float)Host.BrushSize, SKStrokeCap.Round, SKStrokeJoin.Round);
        }

        if (_pointer is { } p)
        {
            overlay.BrushOutline(p.X, p.Y, Host.BrushSize);
        }
    }

    public override void Deactivate()
    {
        _path.Clear();
        _pointer = null;
    }

    public override void PointerLeft() => _pointer = null;
}

/// <summary>
/// Copies one part of the layer over another. The first click (later, Alt + click) chooses what to copy; every stroke
/// starts again from there.
/// </summary>
public sealed class CloneTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private CloneStroke? _stroke;
    private PixelEditRecorder? _recorder;
    private (double X, double Y)? _source;
    private (double X, double Y) _start;
    private (double X, double Y)? _pointer;

    /// <summary>It is already chosen what to copy.</summary>
    public bool HasSource => _source is not null;

    public override void Pressed(CanvasPointer input)
    {
        if (_source is not { } source || input.Modifiers.HasFlag(KeyModifiers.Alt))
        {
            if (Document.Grid.Bounds.Contains((int)Math.Floor(input.X), (int)Math.Floor(input.Y)))
            {
                _source = (input.X, input.Y);
                Host.CloneSourceChanged();
            }

            Host.RedrawOverlay();
            return;
        }

        if (Host.PaintableLayer() is not { } layer)
        {
            return;
        }

        Finish();
        Host.WarnNothingWillShow(input.X, input.Y);
        _start = (input.X, input.Y);
        _recorder = new PixelEditRecorder(Document, layer);
        _stroke = new CloneStroke(_recorder, Document.Selection, (int)Math.Round(source.X - input.X), (int)Math.Round(source.Y - input.Y), Host.BrushOpacity / 100);
        Paint(input.X, input.Y);
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        _pointer = (input.X, input.Y);
        if (_stroke is not null && isPressed)
        {
            Paint(input.X, input.Y);
        }

        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input) => Finish();

    public override void Finish()
    {
        if (_recorder is not null)
        {
            Host.Record(_recorder.Finish("Doc_Clone"));
        }

        (_stroke, _recorder) = (null, null);
    }

    public override void Interrupt() => Finish();

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_source is { } source)
        {
            var (dx, dy) = _stroke is not null && _pointer is { } at ? (at.X - _start.X, at.Y - _start.Y) : (0, 0);
            overlay.CloneSource(source.X + dx, source.Y + dy, Host.BrushSize);
        }

        if (_pointer is { } p)
        {
            overlay.BrushOutline(p.X, p.Y, Host.BrushSize);
        }
    }

    public override void Deactivate()
    {
        Finish();
        (_source, _pointer) = (null, null);
        Host.CloneSourceChanged();
    }

    public override void PointerLeft() => _pointer = null;

    private void Paint(double x, double y)
    {
        var rect = _stroke!.LineTo(x, y, Host.BrushSize, Host.BrushHardness / 100);
        if (!rect.IsEmpty)
        {
            Document.NotifyPixelsChanged(_recorder!.Layer, rect);
        }
    }
}

/// <summary>Hides what is painted over, or brings it back. Alt does the opposite of what the options bar says.</summary>
public sealed class HideTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private MaskStroke? _stroke;
    private RasterItem? _layer;
    private List<IUndoableCommand> _steps = [];
    private string _description = string.Empty;
    private (double X, double Y)? _pointer;

    public override void Pressed(CanvasPointer input)
    {
        Finish();
        if (Host.ChangeableItem() is not { } layer)
        {
            return;
        }

        var hides = (Host.SelectedHideMode?.Value ?? true) != input.Modifiers.HasFlag(KeyModifiers.Alt);
        if (!hides && !layer.HasMask)
        {
            Host.Say("Status_NothingHidden");
            return;
        }

        Host.WarnOutsideSelection(input.X, input.Y);
        _description = hides ? "Doc_Hide" : "Doc_BringBack";
        _layer = layer;
        _steps = Host.PrepareMask(layer, _description);
        _stroke = new MaskStroke(layer.Mask!, Document.Selection, hides, Host.BrushOpacity / 100);
        Paint(input.X, input.Y);
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        _pointer = (input.X, input.Y);
        if (_stroke is not null && isPressed)
        {
            Paint(input.X, input.Y);
        }

        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input) => Finish();

    public override void Finish()
    {
        if (_stroke?.Finish(Document, _layer!, _description) is { } painted)
        {
            Host.Record(new CompositeCommand(_description, [.. _steps, painted]));
        }
        else
        {
            _steps.AsEnumerable().Reverse().ToList().ForEach(s => s.Undo());
        }

        (_stroke, _layer, _steps) = (null, null, []);
    }

    public override void Interrupt() => Finish();

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_pointer is { } p)
        {
            overlay.BrushOutline(p.X, p.Y, Host.BrushSize);
        }
    }

    public override void Deactivate()
    {
        Finish();
        _pointer = null;
    }

    public override void PointerLeft() => _pointer = null;

    private void Paint(double x, double y)
    {
        var rect = _stroke!.LineTo(x, y, Host.BrushSize, Host.BrushHardness / 100);
        if (!rect.IsEmpty)
        {
            Document.NotifyMaskChanged(_layer!, rect);
        }
    }
}

/// <summary>Turns the image a few degrees: drag along something that should be level or upright, or type the angle.</summary>
public sealed class StraightenTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private (double X, double Y)? _from;
    private (double X, double Y) _to;

    public override void Pressed(CanvasPointer input)
    {
        if (input.ClickCount == 1 && Host.CanChangeScope())
        {
            _from = _to = (input.X, input.Y);
        }
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (isPressed && _from is not null)
        {
            _to = (input.X, input.Y);
            Host.RedrawOverlay();
        }
    }

    public override void Released(CanvasPointer input)
    {
        if (_from is { } from)
        {
            _from = null;
            var screen = Host.Viewport.Zoom * Math.Max(Math.Abs(input.X - from.X), Math.Abs(input.Y - from.Y));
            if (screen >= 10)
            {
                Host.StraightenAngle = Math.Round(Host.StraightenAngle + Straightening.AngleOf(from.X, from.Y, input.X, input.Y), 1);
            }

            Host.RedrawOverlay();
        }
    }

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        switch (key)
        {
            case Avalonia.Input.Key.Enter when Host.IsTurned:
                _ = Host.ApplyStraightenCommand.ExecuteAsync(null);
                return true;
            case Avalonia.Input.Key.Escape when _from is not null || Host.IsTurned:
                Interrupt();
                Host.StraightenAngle = 0;
                return true;
            case Avalonia.Input.Key.Left or Avalonia.Input.Key.Right:
                Host.StraightenAngle = Math.Round(Host.StraightenAngle + (key == Avalonia.Input.Key.Left ? -0.1 : 0.1), 1);
                return true;
            default:
                return false;
        }
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        overlay.StraightenFrame(Straightening.Frame(Document.Width, Document.Height, Host.EditsWholeImage ? Host.StraightenAngle : 0), Document.Width, Document.Height);
        if (_from is { } from)
        {
            overlay.Level(from.X, from.Y, _to.X, _to.Y);
        }
    }

    public override void Interrupt()
    {
        _from = null;
        Host.RedrawOverlay();
    }

    public override void Deactivate()
    {
        _from = null;
        Host.StraightenAngle = 0;
    }
}

/// <summary>Moves what is chosen in the panel, or the selected pixels and the selection when there is one. Arrows nudge (Shift: 10 px).</summary>
public sealed class MoveTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private (double X, double Y)? _start;
    private IReadOnlyList<RasterItem> _items = [];
    private int _dx;
    private int _dy;

    public override StandardCursorType Cursor => StandardCursorType.SizeAll;

    public override void Pressed(CanvasPointer input)
    {
        _items = Host.MovableItems();
        if (_items.Count > 0)
        {
            _start = (input.X, input.Y);
            (_dx, _dy) = (0, 0);
        }
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (_start is not { } start || !isPressed)
        {
            return;
        }

        (_dx, _dy) = ((int)Math.Round(input.X - start.X), (int)Math.Round(input.Y - start.Y));
        if (Document.Selection is null)
        {
            Host.Display.SetPreview(_items, SKMatrix.CreateTranslation(_dx, _dy));
        }

        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input)
    {
        if (_start is null)
        {
            return;
        }

        _start = null;
        _ = DropAsync(_dx, _dy);
        (_dx, _dy) = (0, 0);
    }

    /// <summary>What was dragged is seen where it was left until it is really there.</summary>
    private async Task DropAsync(int dx, int dy)
    {
        try
        {
            await Host.MoveContentAsync(_items, dx, dy);
        }
        finally
        {
            Host.Display.SetPreview([], SKMatrix.Identity);
        }
    }

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        var step = modifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        (int X, int Y)? delta = key switch
        {
            Avalonia.Input.Key.Left => (-step, 0),
            Avalonia.Input.Key.Right => (step, 0),
            Avalonia.Input.Key.Up => (0, -step),
            Avalonia.Input.Key.Down => (0, step),
            _ => null,
        };
        if (delta is not { } d || Host.MovableItems() is not { Count: > 0 } items)
        {
            return false;
        }

        _ = Host.MoveContentAsync(items, d.X, d.Y, isNudge: true);
        return true;
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_start is not null && Host.SelectionPath is { } path)
        {
            overlay.Outline(path, _dx, _dy);
        }
    }

    public override void Deactivate()
    {
        _start = null;
        Host.Display.SetPreview([], SKMatrix.Identity);
    }
}

/// <summary>Paint bucket: fills the region similar to the clicked pixel (tolerance, contiguous) with the foreground color.</summary>
public sealed class FillTool(RasterDocumentViewModel host) : RasterTool(host)
{
    public override void Pressed(CanvasPointer input) => _ = Host.FillAtAsync((int)Math.Floor(input.X), (int)Math.Floor(input.Y));
}

/// <summary>Eyedropper: click or drag sets the foreground color from the composite; right button sets the background.</summary>
public sealed class EyedropperTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private bool _background;

    public override void Pressed(CanvasPointer input)
    {
        _background = input.IsRightButton;
        Host.PickColor(input.X, input.Y, _background);
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (isPressed)
        {
            Host.PickColor(input.X, input.Y, _background);
        }
    }
}

/// <summary>Text: click where the text starts; a dialog asks for the text, font, size and color.</summary>
public sealed class TextTool(RasterDocumentViewModel host) : RasterTool(host)
{
    public override StandardCursorType Cursor => StandardCursorType.Ibeam;

    public override void Pressed(CanvasPointer input) => _ = Host.AddTextAsync(input.X, input.Y);
}

/// <summary>
/// Crop: starts with a frame around the whole image. Drag its edges, drag inside to move it, or drag elsewhere to
/// draw another one. Enter or double-click applies it, Escape starts over.
/// </summary>
public sealed class CropTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private const double Reach = 9;

    private SKRect? _frame;
    private Grip _grip;
    private (double X, double Y) _anchor;
    private (SKRect Frame, double X, double Y) _from;
    private StandardCursorType _cursor = StandardCursorType.Cross;

    [Flags]
    private enum Grip
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
        Inside = 16,
        New = 32,
    }

    public override StandardCursorType Cursor => _cursor;

    /// <summary>The frame leaves something out, so there is something to apply.</summary>
    public bool HasFrame => _frame is { } frame && frame != Whole;

    /// <summary>What it starts from: the image, or what is seen of a layer.</summary>
    private SKRect Whole { get; set; }

    public override void Activate()
    {
        Measure();
        Show(Fitted(Whole));
    }

    private void Measure()
    {
        var area = Host.CropArea();
        Whole = SKRect.Create(area.X, area.Y, area.Width, area.Height);
    }

    public override void Pressed(CanvasPointer input)
    {
        if (!Host.CanChangeScope())
        {
            return;
        }

        if (input.ClickCount == 2 && HasFrame)
        {
            Apply();
            return;
        }

        _grip = GripAt(input);
        _from = (_frame ?? Whole, input.X, input.Y);
        if (_grip == Grip.New)
        {
            _anchor = (Math.Clamp(input.X, Whole.Left, Whole.Right), Math.Clamp(input.Y, Whole.Top, Whole.Bottom));
        }
        else if (IsCorner(_grip))
        {
            _anchor = (_grip.HasFlag(Grip.Left) ? _from.Frame.Right : _from.Frame.Left, _grip.HasFlag(Grip.Top) ? _from.Frame.Bottom : _from.Frame.Top);
        }
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (!isPressed || _grip == Grip.None)
        {
            _cursor = CursorFor(GripAt(input));
            return;
        }

        var (x, y) = (Math.Clamp(input.X, Whole.Left, Whole.Right), Math.Clamp(input.Y, Whole.Top, Whole.Bottom));
        SKRect? next = _grip switch
        {
            Grip.Inside => Shifted(input.X - _from.X, input.Y - _from.Y),
            Grip.New => Between(_anchor, x, y),
            _ when IsCorner(_grip) => Between(_anchor, x, y),
            _ => WithEdge(x, y),
        };
        if (next is { } frame)
        {
            Show(frame);
        }
    }

    public override void Released(CanvasPointer input) => _grip = Grip.None;

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        switch (key)
        {
            case Avalonia.Input.Key.Enter when HasFrame:
                Apply();
                return true;
            case Avalonia.Input.Key.Escape when HasFrame:
                Reset();
                return true;
            default:
                return false;
        }
    }

    public void Apply()
    {
        if (!HasFrame || _frame is not { } frame)
        {
            return;
        }

        _grip = Grip.None;
        _ = Host.CropAsync(PixelRect.Enclosing(frame.Left, frame.Top, frame.Right, frame.Bottom));
    }

    /// <summary>Back to a frame around the whole image (Escape, a new image size).</summary>
    public void Reset()
    {
        _grip = Grip.None;
        Measure();
        Show(Whole);
    }

    /// <summary>The proportion changed: the frame takes it without moving its centre.</summary>
    public void Refit()
    {
        if (_frame is { } frame)
        {
            Show(Fitted(frame));
        }
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_frame is { IsEmpty: false } frame)
        {
            overlay.CropFrame(frame, Whole);
        }
    }

    public override void Interrupt() => _grip = Grip.None;

    public override void Deactivate()
    {
        _grip = Grip.None;
        _frame = null;
        Host.CropChanged();
        Host.RedrawOverlay();
    }

    private void Show(SKRect frame)
    {
        _frame = frame;
        Host.CropChanged();
        Host.RedrawOverlay();
    }

    private static bool IsCorner(Grip grip) => (grip & (Grip.Left | Grip.Right)) != 0 && (grip & (Grip.Top | Grip.Bottom)) != 0;

    private Grip GripAt(CanvasPointer input)
    {
        if (_frame is not { } frame)
        {
            return Grip.New;
        }

        // Thin frames keep a middle to grab.
        var reachX = Math.Min(Reach / Host.Viewport.Zoom, Math.Max(1, frame.Width / 3));
        var reachY = Math.Min(Reach / Host.Viewport.Zoom, Math.Max(1, frame.Height / 3));
        if (input.X < frame.Left - reachX || input.X > frame.Right + reachX || input.Y < frame.Top - reachY || input.Y > frame.Bottom + reachY)
        {
            return Grip.New;
        }

        var grip = Grip.None;
        grip |= Math.Abs(input.X - frame.Left) <= reachX ? Grip.Left : Math.Abs(input.X - frame.Right) <= reachX ? Grip.Right : Grip.None;
        grip |= Math.Abs(input.Y - frame.Top) <= reachY ? Grip.Top : Math.Abs(input.Y - frame.Bottom) <= reachY ? Grip.Bottom : Grip.None;
        return grip != Grip.None ? grip : HasFrame ? Grip.Inside : Grip.New;
    }

    private static StandardCursorType CursorFor(Grip grip) => grip switch
    {
        Grip.Inside => StandardCursorType.SizeAll,
        Grip.Left or Grip.Right => StandardCursorType.SizeWestEast,
        Grip.Top or Grip.Bottom => StandardCursorType.SizeNorthSouth,
        Grip.Left | Grip.Top => StandardCursorType.TopLeftCorner,
        Grip.Right | Grip.Bottom => StandardCursorType.BottomRightCorner,
        Grip.Right | Grip.Top => StandardCursorType.TopRightCorner,
        Grip.Left | Grip.Bottom => StandardCursorType.BottomLeftCorner,
        _ => StandardCursorType.Cross,
    };

    private SKRect Shifted(double dx, double dy)
    {
        var frame = _from.Frame;
        var x = Math.Round(Math.Clamp(frame.Left + dx, Whole.Left, Whole.Right - frame.Width));
        var y = Math.Round(Math.Clamp(frame.Top + dy, Whole.Top, Whole.Bottom - frame.Height));
        return SKRect.Create((float)x, (float)y, frame.Width, frame.Height);
    }

    /// <summary>Frame between a fixed corner and the pointer, in the chosen proportion and inside the image.</summary>
    private SKRect? Between((double X, double Y) anchor, double x, double y)
    {
        var (dx, dy) = (x - anchor.X, y - anchor.Y);
        var (w, h) = (Math.Abs(dx), Math.Abs(dy));
        if (Host.CropRatioValue(h > w) is { } ratio)
        {
            w = Math.Max(w, h * ratio);
            var roomX = dx < 0 ? anchor.X - Whole.Left : Whole.Right - anchor.X;
            var roomY = dy < 0 ? anchor.Y - Whole.Top : Whole.Bottom - anchor.Y;
            w = Math.Min(w, Math.Min(roomX, roomY * ratio));
            h = w / ratio;
        }

        var (left, top) = (Math.Round(dx < 0 ? anchor.X - w : anchor.X), Math.Round(dy < 0 ? anchor.Y - h : anchor.Y));
        var (right, bottom) = (Math.Round(dx < 0 ? anchor.X : anchor.X + w), Math.Round(dy < 0 ? anchor.Y : anchor.Y + h));
        return right - left >= 1 && bottom - top >= 1 ? new SKRect((float)left, (float)top, (float)right, (float)bottom) : null;
    }

    private SKRect? WithEdge(double x, double y)
    {
        var frame = _from.Frame;
        if (Host.CropRatioValue(frame.Height > frame.Width) is { } ratio)
        {
            return _grip switch
            {
                Grip.Left => Between((frame.Right, frame.Top), x, frame.Top + ((frame.Right - x) / ratio)),
                Grip.Right => Between((frame.Left, frame.Top), x, frame.Top + ((x - frame.Left) / ratio)),
                Grip.Top => Between((frame.Left, frame.Bottom), frame.Left + ((frame.Bottom - y) * ratio), y),
                _ => Between((frame.Left, frame.Top), frame.Left + ((y - frame.Top) * ratio), y),
            };
        }

        return _grip switch
        {
            Grip.Left => frame with { Left = (float)Math.Round(Math.Min(x, frame.Right - 1)) },
            Grip.Right => frame with { Right = (float)Math.Round(Math.Max(x, frame.Left + 1)) },
            Grip.Top => frame with { Top = (float)Math.Round(Math.Min(y, frame.Bottom - 1)) },
            _ => frame with { Bottom = (float)Math.Round(Math.Max(y, frame.Top + 1)) },
        };
    }

    private SKRect Fitted(SKRect frame)
    {
        if (Host.CropRatioValue(frame.Height > frame.Width) is not { } ratio)
        {
            return frame;
        }

        var w = Math.Max(1, Math.Round(Math.Min(frame.Width, frame.Height * ratio)));
        var h = Math.Max(1, Math.Round(w / ratio));
        return SKRect.Create((float)Math.Round(frame.MidX - (w / 2)), (float)Math.Round(frame.MidY - (h / 2)), (float)w, (float)Math.Min(h, frame.Height));
    }
}

/// <summary>Rectangle, ellipse and line, filled or stroked with the foreground color. Shift keeps proportions or 45° steps.</summary>
public sealed class ShapeTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private (double X, double Y)? _start;
    private (double X, double Y) _end;

    public override void Pressed(CanvasPointer input)
    {
        if (Host.PaintableLayer() is not null)
        {
            _start = (input.X, input.Y);
            _end = _start.Value;
        }
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (_start is not { } start || !isPressed)
        {
            return;
        }

        _end = (input.X, input.Y);
        if (input.Modifiers.HasFlag(KeyModifiers.Shift))
        {
            _end = Host.ShapeKind == ShapeKind.Line ? Snap45(start, _end) : Constrain(start.X, start.Y, _end.X, _end.Y, 1);
        }

        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input)
    {
        if (_start is not { } start)
        {
            return;
        }

        _start = null;
        if (Math.Abs(_end.X - start.X) < 0.5 && Math.Abs(_end.Y - start.Y) < 0.5)
        {
            Host.Say("Status_DragToDraw");
            Host.RedrawOverlay();
            return;
        }

        using var path = Path(start);
        using var paint = Paint();
        Host.PaintPath(path, paint, "Doc_Shape");
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_start is { } start)
        {
            using var path = Path(start);
            using var paint = Paint();
            overlay.Shape(path, Host.ForegroundSk, Host.BrushOpacity / 100, paint.Style, paint.StrokeWidth, paint.StrokeCap);
        }
    }

    public override void Deactivate() => _start = null;

    private SKPath Path((double X, double Y) start)
    {
        var path = new SKPath();
        var rect = new SKRect((float)Math.Min(start.X, _end.X), (float)Math.Min(start.Y, _end.Y), (float)Math.Max(start.X, _end.X), (float)Math.Max(start.Y, _end.Y));
        switch (Host.ShapeKind)
        {
            case ShapeKind.Line:
                path.MoveTo((float)start.X, (float)start.Y);
                path.LineTo((float)_end.X, (float)_end.Y);
                break;
            case ShapeKind.Ellipse:
                path.AddOval(rect);
                break;
            default:
                path.AddRect(rect);
                break;
        }

        return path;
    }

    private SKPaint Paint() => new()
    {
        Style = Host.ShapeKind != ShapeKind.Line && Host.ShapeFilled ? SKPaintStyle.Fill : SKPaintStyle.Stroke,
        StrokeWidth = (float)Host.StrokeWidth,
        StrokeCap = Host.ShapeKind == ShapeKind.Line ? SKStrokeCap.Round : SKStrokeCap.Butt,
        StrokeJoin = SKStrokeJoin.Miter,
        IsAntialias = true,
    };

    private static (double X, double Y) Snap45((double X, double Y) start, (double X, double Y) end)
    {
        var (dx, dy) = (end.X - start.X, end.Y - start.Y);
        var angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        return (start.X + (Math.Cos(angle) * length), start.Y + (Math.Sin(angle) * length));
    }
}
