using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.Controls;

/// <summary>Illustration surface: pasteboard, artboard, optional grid, the scene pictures and tool overlays.</summary>
public sealed class VectorCanvas : ZoomPanCanvas
{
    private readonly SceneCache _cache = new();

    public VectorCanvas() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public static readonly StyledProperty<VectorDisplay?> DisplayProperty =
        AvaloniaProperty.Register<VectorCanvas, VectorDisplay?>(nameof(Display));

    public VectorDisplay? Display
    {
        get => GetValue(DisplayProperty);
        set => SetValue(DisplayProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DisplayProperty)
        {
            if (change.GetOldValue<VectorDisplay?>() is { } old)
            {
                old.Changed -= OnDisplayChanged;
            }

            if (change.GetNewValue<VectorDisplay?>() is { } display)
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
        _cache.Release();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => InvalidateVisual();

    private SKColor Workspace()
    {
        var color = (this.ThemeBrush("Lz.Workspace") as ISolidColorBrush)?.Color ?? Colors.Gray;
        return new SKColor(color.R, color.G, color.B);
    }

    protected override void Placed()
    {
        if (Display is not { } display || Viewport is not { } viewport || Bounds.Width < 2 || Bounds.Height < 2)
        {
            return;
        }

        display.ViewSize = (Bounds.Width, Bounds.Height);
        if (!viewport.IsPlaced)
        {
            var artboard = display.Document.Artboard;
            viewport.Fit(Bounds.Width, Bounds.Height, (int)Math.Ceiling(artboard.Width), (int)Math.Ceiling(artboard.Height), 40);
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Display is not { } display || Viewport is not { } viewport)
        {
            return;
        }

        var (still, live) = display.Pictures();
        var overlay = InputHandler?.CreateOverlay(viewport);
        var toScreen = SKMatrix.CreateScaleTranslation((float)viewport.Zoom, (float)viewport.Zoom, (float)viewport.OffsetX, (float)viewport.OffsetY);
        context.Custom(new DrawOperation(new Rect(Bounds.Size), toScreen, display.Document.Artboard, _cache, still, live,
            display.ShowGrid ? display.GridSize : 0, overlay, Workspace()));
    }

    private sealed class DrawOperation(Rect bounds, SKMatrix toScreen, Artboard artboard, SceneCache cache, SKPicture still, SKPicture? live, double grid, ICanvasOverlay? overlay, SKColor workspace)
        : ICustomDrawOperation
    {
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
            var probe = FrameProbe.Start();
            var canvas = lease.SkCanvas;
            canvas.Save();
            canvas.ClipRect(SKRect.Create(0, 0, (float)bounds.Width, (float)bounds.Height));
            canvas.Clear(workspace);
            var page = toScreen.MapRect(SKRect.Create((float)artboard.Width, (float)artboard.Height));
            using (var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 90), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4) })
            {
                canvas.DrawRect(SKRect.Inflate(page, 1, 1), shadow);
            }

            using (var white = new SKPaint { Color = SKColors.White })
            {
                canvas.DrawRect(page, white);
            }

            if (grid > 0)
            {
                DrawGrid(canvas, page, grid * toScreen.ScaleX);
            }

            cache.Draw(canvas, lease.GrContext, still, toScreen);
            if (live is not null)
            {
                canvas.Save();
                canvas.Concat(toScreen);
                canvas.DrawPicture(live);
                canvas.Restore();
            }

            overlay?.Draw(canvas);
            canvas.Restore();
            FrameProbe.Stop(probe, lease.GrContext, "vector");
            MemoryProbe.Observe(lease.GrContext, null);
        }

        private static void DrawGrid(SKCanvas canvas, SKRect page, double step)
        {
            while (step < 8)
            {
                step *= 5;
            }

            using var paint = new SKPaint { Color = new SKColor(0, 120, 215, 40), StrokeWidth = 1 };
            for (var x = page.Left; x <= page.Right + 0.5; x += (float)step)
            {
                canvas.DrawLine(MathF.Round(x) + 0.5f, page.Top, MathF.Round(x) + 0.5f, page.Bottom, paint);
            }

            for (var y = page.Top; y <= page.Bottom + 0.5; y += (float)step)
            {
                canvas.DrawLine(page.Left, MathF.Round(y) + 0.5f, page.Right, MathF.Round(y) + 0.5f, paint);
            }
        }
    }
}
