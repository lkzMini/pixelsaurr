using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.Controls;

/// <summary>
/// Raster editing surface: draws the composite through <see cref="CompositeTileCache"/> on Skia
/// (GPU when available), handles zoom and pan, and forwards tool input in image coordinates.
/// </summary>
public sealed class RasterCanvas : ZoomPanCanvas
{
    public static readonly StyledProperty<RasterDisplay?> DisplayProperty =
        AvaloniaProperty.Register<RasterCanvas, RasterDisplay?>(nameof(Display));


    public RasterDisplay? Display
    {
        get => GetValue(DisplayProperty);
        set => SetValue(DisplayProperty, value);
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
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Display = null;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnViewportChanged()
    {
        UpdateVisible();
        InvalidateVisual();
    }

    /// <summary>Tells the display/viewport about the view size; fits the image the first time it is shown.</summary>
    protected override void Placed()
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
            display.SetView(viewport.VisibleImageRect(Bounds.Width, Bounds.Height), viewport.Zoom);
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
        var overlay = display.Before is null ? InputHandler?.CreateOverlay(viewport) : null;
        context.Custom(new DrawOperation(new Rect(Bounds.Size), display.Cache, display.Live, viewport.Zoom, viewport.OffsetX, viewport.OffsetY,
            document.Width, document.Height, display.PreviewAngle, display.Before, overlay));
    }

    private sealed class DrawOperation(Rect bounds, CompositeTileCache cache, LiveView live, double zoom, double offsetX, double offsetY,
        int imageWidth, int imageHeight, double angle, SKImage? before, ICanvasOverlay? overlay) : ICustomDrawOperation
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
            if (before is not null)
            {
                var fit = Math.Min((float)imageWidth / before.Width, (float)imageHeight / before.Height);
                var place = SKRect.Create((imageWidth - (before.Width * fit)) / 2, (imageHeight - (before.Height * fit)) / 2, before.Width * fit, before.Height * fit);
                canvas.DrawImage(before, place, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }

            if (angle != 0)
            {
                canvas.RotateDegrees((float)angle, imageWidth / 2f, imageHeight / 2f);
                visible = new Core.Raster.PixelRect(0, 0, imageWidth, imageHeight);
            }

            var sampling = zoom >= 1 && angle == 0
                ? new SKSamplingOptions(SKFilterMode.Nearest)
                : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            if (before is null && (angle != 0 || !live.Draw(canvas, zoom >= 1 ? sampling : new SKSamplingOptions(SKFilterMode.Linear))))
            {
                cache.Draw(canvas, visible, sampling);
            }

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

/// <param name="Pressure">0 to 1 from a tablet pen; null with a mouse.</param>
public readonly record struct CanvasPointer(double X, double Y, bool IsRightButton, KeyModifiers Modifiers, int ClickCount, double? Pressure = null);

/// <summary>Something drawn over the image in screen coordinates (selection, crop frame, brush outline…).</summary>
public interface ICanvasOverlay
{
    void Draw(SKCanvas canvas);
}

/// <summary>Receives canvas input in image coordinates (implemented by the active tool host).</summary>
public interface ICanvasInputHandler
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
