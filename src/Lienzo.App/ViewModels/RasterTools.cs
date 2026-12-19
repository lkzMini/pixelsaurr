using Avalonia.Input;
using Lienzo.App.Controls;
using Lienzo.Core.Documents;
using Lienzo.Core.Raster;
using Lienzo.Imaging;
using SkiaSharp;

namespace Lienzo.App.ViewModels;

public enum RasterToolKind
{
    Move,
    RectangleSelect,
    EllipseSelect,
    Lasso,
    Brush,
    Eraser,
    Fill,
    Eyedropper,
    Text,
    Crop,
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

    /// <summary>The user switched to another tool: drop any unfinished interaction.</summary>
    public virtual void Deactivate()
    {
    }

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

/// <summary>Rectangle, ellipse and lasso selection. Shift adds, Alt subtracts, Shift+Alt intersects.</summary>
public sealed class SelectionTool(RasterDocumentViewModel host, RasterToolKind kind) : RasterTool(host)
{
    private readonly List<SKPoint> _lasso = [];
    private (double X, double Y)? _start;
    private (double X, double Y) _end;
    private SelectionMode _mode;
    private bool _square;

    public override void Pressed(CanvasPointer input)
    {
        _start = (input.X, input.Y);
        _end = _start.Value;
        _mode = (input.Modifiers & (KeyModifiers.Shift | KeyModifiers.Alt)) switch
        {
            KeyModifiers.Shift => SelectionMode.Add,
            KeyModifiers.Alt => SelectionMode.Subtract,
            KeyModifiers.Shift | KeyModifiers.Alt => SelectionMode.Intersect,
            _ => SelectionMode.Replace,
        };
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
        _square = _mode == SelectionMode.Replace && input.Modifiers.HasFlag(KeyModifiers.Shift);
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
        using var shape = Shape(start);
        if (shape.IsEmpty || shape.Bounds.Width * Host.Viewport.Zoom < 2 && shape.Bounds.Height * Host.Viewport.Zoom < 2)
        {
            if (_mode == SelectionMode.Replace && Document.Selection is not null)
            {
                Host.SetSelection(null, "Doc_Deselect");
            }

            Host.RedrawOverlay();
            return;
        }

        Host.SetSelection(Selections.Combine(Document.Selection, shape, _mode, Document.Width, Document.Height), "Doc_Select");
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

    public override void Released(CanvasPointer input)
    {
        if (_stroke is null || _recorder is null)
        {
            return;
        }

        _stroke.Dispose();
        _stroke = null;
        _lastEnd = (input.X, input.Y);
        Host.Record(_recorder.Finish(erase ? "Doc_Erase" : "Doc_Paint"));
        _recorder = null;
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_pointer is { } p)
        {
            overlay.BrushOutline(p.X, p.Y, Host.BrushSize);
        }
    }

    public override void Deactivate()
    {
        if (_stroke is not null)
        {
            Released(new CanvasPointer(_lastEnd?.X ?? 0, _lastEnd?.Y ?? 0, false, KeyModifiers.None, 0));
        }

        _pointer = null;
        _lastEnd = null;
    }

    public void PointerLeft() => _pointer = null;

    public void Dispose() => _stroke?.Dispose();

    private void Paint(double x, double y)
    {
        var rect = _stroke!.LineTo(x, y, Host.BrushSize, Host.BrushHardness / 100);
        if (!rect.IsEmpty)
        {
            Document.NotifyPixelsChanged(_recorder!.Layer, rect);
        }
    }
}

/// <summary>Moves the layer, or the selected pixels and the selection when there is one. Arrows nudge (Shift: 10 px).</summary>
public sealed class MoveTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private (double X, double Y)? _start;
    private RasterLayer? _layer;
    private int _dx;
    private int _dy;

    public override StandardCursorType Cursor => StandardCursorType.SizeAll;

    public override void Pressed(CanvasPointer input)
    {
        _layer = Host.PaintableLayer();
        if (_layer is not null)
        {
            _start = (input.X, input.Y);
            (_dx, _dy) = (0, 0);
        }
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (_start is not { } start || _layer is null || !isPressed)
        {
            return;
        }

        (_dx, _dy) = ((int)Math.Round(input.X - start.X), (int)Math.Round(input.Y - start.Y));
        if (Document.Selection is null)
        {
            Host.Display.SetPreviewOffset(_layer, _dx, _dy);
        }

        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input)
    {
        if (_start is null || _layer is null)
        {
            return;
        }

        _start = null;
        Host.Display.SetPreviewOffset(null, 0, 0);
        _ = Host.MoveContentAsync(_layer, _dx, _dy);
        (_dx, _dy) = (0, 0);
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
        if (delta is not { } d || Host.PaintableLayer() is not { } layer)
        {
            return false;
        }

        _ = Host.MoveContentAsync(layer, d.X, d.Y);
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
        Host.Display.SetPreviewOffset(null, 0, 0);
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

/// <summary>Crop: drag a frame (free or with a ratio); Enter or double-click applies it, Escape cancels.</summary>
public sealed class CropTool(RasterDocumentViewModel host) : RasterTool(host)
{
    private (double X, double Y)? _start;
    private SKRect? _frame;

    public bool HasFrame => _frame is not null;

    public override void Pressed(CanvasPointer input)
    {
        if (input.ClickCount == 2 && _frame is not null)
        {
            Apply();
            return;
        }

        _start = (Math.Clamp(input.X, 0, Document.Width), Math.Clamp(input.Y, 0, Document.Height));
        _frame = null;
        Host.CropChanged();
    }

    public override void Moved(CanvasPointer input, bool isPressed)
    {
        if (_start is not { } start || !isPressed)
        {
            return;
        }

        var (x, y) = Constrain(start.X, start.Y, Math.Clamp(input.X, 0, Document.Width), Math.Clamp(input.Y, 0, Document.Height), Host.CropRatioValue(start, input));
        var rect = new SKRect((float)Math.Round(Math.Min(start.X, x)), (float)Math.Round(Math.Min(start.Y, y)),
            (float)Math.Round(Math.Max(start.X, x)), (float)Math.Round(Math.Max(start.Y, y)));
        rect.Intersect(SKRect.Create(0, 0, Document.Width, Document.Height));
        _frame = rect.Width >= 1 && rect.Height >= 1 ? rect : null;
        Host.CropChanged();
        Host.RedrawOverlay();
    }

    public override void Released(CanvasPointer input) => _start = null;

    public override bool Key(Key key, KeyModifiers modifiers)
    {
        switch (key)
        {
            case Avalonia.Input.Key.Enter when _frame is not null:
                Apply();
                return true;
            case Avalonia.Input.Key.Escape when _frame is not null:
                Deactivate();
                return true;
            default:
                return false;
        }
    }

    public void Apply()
    {
        if (_frame is not { } frame)
        {
            return;
        }

        Deactivate();
        _ = Host.CropAsync(PixelRect.Enclosing(frame.Left, frame.Top, frame.Right, frame.Bottom));
    }

    public override void DrawOverlay(RasterOverlay overlay)
    {
        if (_frame is { } frame)
        {
            overlay.CropFrame(frame, Document.Width, Document.Height);
        }
    }

    public override void Deactivate()
    {
        _start = null;
        _frame = null;
        Host.CropChanged();
        Host.RedrawOverlay();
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
