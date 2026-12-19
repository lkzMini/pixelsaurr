using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using Lienzo.App.Services;
using Lienzo.Core.Raster;
using Lienzo.Imaging;
using SkiaSharp;

namespace Lienzo.App.Controls;

/// <summary>
/// Raster editing surface: draws the composite through <see cref="CompositeTileCache"/> on Skia
/// (GPU when available), handles zoom and pan, and forwards tool input in image coordinates.
/// </summary>
public sealed class RasterCanvas : Control, IDocumentCanvas
{
    public static readonly StyledProperty<RasterDisplay?> DisplayProperty =
        AvaloniaProperty.Register<RasterCanvas, RasterDisplay?>(nameof(Display));

    public static readonly StyledProperty<Viewport?> ViewportProperty =
        AvaloniaProperty.Register<RasterCanvas, Viewport?>(nameof(Viewport));

    public static readonly StyledProperty<IRasterInputHandler?> InputHandlerProperty =
        AvaloniaProperty.Register<RasterCanvas, IRasterInputHandler?>(nameof(InputHandler));

    private bool _spaceDown;
    private Point? _panFrom;

    public RasterCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public RasterDisplay? Display
    {
        get => GetValue(DisplayProperty);
        set => SetValue(DisplayProperty, value);
    }

    public Viewport? Viewport
    {
        get => GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    public IRasterInputHandler? InputHandler
    {
        get => GetValue(InputHandlerProperty);
        set => SetValue(InputHandlerProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DisplayProperty)
        {
            if (change.GetOldValue<RasterDisplay?>() is { } old)
            {
                old.Changed -= OnDisplayChanged;
            }

            if (change.GetNewValue<RasterDisplay?>() is { } display)
            {
                display.Changed += OnDisplayChanged;
            }

            Placed();
        }
        else if (change.Property == ViewportProperty)
        {
            if (change.GetOldValue<Viewport?>() is { } old)
            {
                old.Changed -= OnViewportChanged;
            }

            if (change.GetNewValue<Viewport?>() is { } viewport)
            {
                viewport.Changed += OnViewportChanged;
            }

            Placed();
        }
        else if (change.Property == BoundsProperty)
        {
            Placed();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Display = null;
        Viewport = null;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnViewportChanged(object? sender, EventArgs e)
    {
        UpdateVisible();
        InvalidateVisual();
    }

    /// <summary>Tells the display/viewport about the view size; fits the image the first time it is shown.</summary>
    private void Placed()
    {
        if (Display is not { } display || Viewport is not { } viewport || Bounds.Width < 2 || Bounds.Height < 2)
        {
            return;
        }

        display.ViewSize = (Bounds.Width, Bounds.Height);
        if (!viewport.IsPlaced)
        {
            viewport.Fit(Bounds.Width, Bounds.Height, display.Document.Width, display.Document.Height);
        }

        UpdateVisible();
        InvalidateVisual();
    }

    private void UpdateVisible()
    {
        if (Viewport is { } viewport && Display is { } display)
        {
            display.Cache.SetVisible(viewport.VisibleImageRect(Bounds.Width, Bounds.Height));
        }
    }

    /// <summary>Asks for a repaint of tool overlays (selection outline, brush cursor…).</summary>
    public void InvalidateOverlay() => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        if (Display is not { } display || Viewport is not { } viewport)
        {
            return;
        }

        var document = display.Document;
        var overlay = InputHandler?.CreateOverlay(viewport);
        context.Custom(new DrawOperation(new Rect(Bounds.Size), display.Cache, viewport.Zoom, viewport.OffsetX, viewport.OffsetY,
            document.Width, document.Height, overlay));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Viewport is not { } viewport)
        {
            return;
        }

        var p = e.GetPosition(this);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            viewport.PanBy(e.Delta.Y * 60, 0);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            viewport.PanBy(e.Delta.X * 60, e.Delta.Y * 60);
        }
        else if (e.Delta.Y != 0)
        {
            var factor = Math.Pow(1.25, e.Delta.Y);
            viewport.ZoomAt(viewport.Zoom * factor, p.X, p.Y);
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Space && !_spaceDown)
        {
            _spaceDown = true;
            Cursor = new Cursor(StandardCursorType.Hand);
            e.Handled = true;
        }
        else
        {
            InputHandler?.KeyDown(e);
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space)
        {
            _spaceDown = false;
            Cursor = InputHandler?.Cursor;
            e.Handled = true;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsMiddleButtonPressed || (_spaceDown && point.Properties.IsLeftButtonPressed))
        {
            _panFrom = point.Position;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (Viewport is { } viewport && InputHandler is { } handler)
        {
            var (x, y) = viewport.ToImage(point.Position.X, point.Position.Y);
            e.Pointer.Capture(this);
            handler.PointerPressed(new CanvasPointer(x, y, point.Properties.IsRightButtonPressed, e.KeyModifiers, e.ClickCount));
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_panFrom is { } from && Viewport is { } panned)
        {
            panned.PanBy(position.X - from.X, position.Y - from.Y);
            _panFrom = position;
            return;
        }

        if (Viewport is { } viewport && InputHandler is { } handler)
        {
            if (!_spaceDown && Cursor != handler.Cursor)
            {
                Cursor = handler.Cursor;
            }

            var (x, y) = viewport.ToImage(position.X, position.Y);
            handler.PointerMoved(new CanvasPointer(x, y, false, e.KeyModifiers, 0), e.GetCurrentPoint(this).Properties.IsLeftButtonPressed);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_panFrom is not null)
        {
            _panFrom = null;
            e.Pointer.Capture(null);
            return;
        }

        if (Viewport is { } viewport && InputHandler is { } handler)
        {
            var position = e.GetPosition(this);
            var (x, y) = viewport.ToImage(position.X, position.Y);
            e.Pointer.Capture(null);
            handler.PointerReleased(new CanvasPointer(x, y, e.InitialPressMouseButton == MouseButton.Right, e.KeyModifiers, 0));
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        InputHandler?.PointerLeft();
    }

    private sealed class DrawOperation(Rect bounds, CompositeTileCache cache, double zoom, double offsetX, double offsetY,
        int imageWidth, int imageHeight, ICanvasOverlay? overlay) : ICustomDrawOperation
    {
        private static readonly SKShader Checker = CreateChecker();

        public Rect Bounds => bounds;

        public bool HitTest(Point p) => bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Dispose()
        {
        }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature)
            {
                return;
            }

            using var lease = feature.Lease();
            MemoryProbe.Observe(lease.GrContext, cache);
            var canvas = lease.SkCanvas;
            canvas.Save();
            canvas.ClipRect(SKRect.Create(0, 0, (float)bounds.Width, (float)bounds.Height));
            var imageRect = SKRect.Create((float)offsetX, (float)offsetY, (float)(imageWidth * zoom), (float)(imageHeight * zoom));
            using (var paint = new SKPaint { Shader = Checker })
            {
                canvas.DrawRect(imageRect, paint);
            }

            canvas.Save();
            canvas.Translate((float)offsetX, (float)offsetY);
            canvas.Scale((float)zoom);
            var visible = Core.Raster.PixelRect.Enclosing(-offsetX / zoom, -offsetY / zoom, (bounds.Width - offsetX) / zoom, (bounds.Height - offsetY) / zoom);
            var sampling = zoom >= 1
                ? new SKSamplingOptions(SKFilterMode.Nearest)
                : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            cache.Draw(canvas, visible, sampling);
            canvas.Restore();

            using (var border = new SKPaint { Color = new SKColor(0, 0, 0, 90), Style = SKPaintStyle.Stroke, StrokeWidth = 1 })
            {
                canvas.DrawRect(SKRect.Inflate(imageRect, 0.5f, 0.5f), border);
            }

            overlay?.Draw(canvas);
            canvas.Restore();
        }

        private static SKShader CreateChecker()
        {
            using var bitmap = new SKBitmap(16, 16);
            using (var c = new SKCanvas(bitmap))
            {
                c.Clear(new SKColor(0xCC, 0xCC, 0xCC));
                using var dark = new SKPaint { Color = new SKColor(0x99, 0x99, 0x99) };
                c.DrawRect(0, 0, 8, 8, dark);
                c.DrawRect(8, 8, 8, 8, dark);
            }

            return SKShader.CreateBitmap(bitmap, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
        }
    }
}

public readonly record struct CanvasPointer(double X, double Y, bool IsRightButton, KeyModifiers Modifiers, int ClickCount);

/// <summary>Something drawn over the image in screen coordinates (selection, crop frame, brush outline…).</summary>
public interface ICanvasOverlay
{
    void Draw(SKCanvas canvas);
}

/// <summary>Receives canvas input in image coordinates (implemented by the active tool host).</summary>
public interface IRasterInputHandler
{
    Cursor? Cursor { get; }

    void PointerPressed(CanvasPointer input);

    void PointerMoved(CanvasPointer input, bool isPressed);

    void PointerReleased(CanvasPointer input);

    void PointerLeft();

    void KeyDown(KeyEventArgs e);

    /// <summary>Snapshot of the overlay to draw this frame (it is rendered on another thread).</summary>
    ICanvasOverlay? CreateOverlay(Viewport viewport);
}
