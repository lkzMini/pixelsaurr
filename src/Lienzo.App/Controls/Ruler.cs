using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lienzo.Core.Raster;

namespace Lienzo.App.Controls;

/// <summary>Pixel ruler along the top or left edge of the canvas, following the viewport.</summary>
public sealed class Ruler : Control
{
    public const double Thickness = 20;

    public static readonly StyledProperty<Viewport?> ViewportProperty =
        AvaloniaProperty.Register<Ruler, Viewport?>(nameof(Viewport));

    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<Ruler, Orientation>(nameof(Orientation));

    /// <summary>Distance between the ruler's origin and the canvas origin along the ruler (the corner square).</summary>
    public static readonly StyledProperty<double> OriginProperty =
        AvaloniaProperty.Register<Ruler, double>(nameof(Origin));

    private static readonly int[] Steps = [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 2500, 5000, 10000];
    private static readonly IBrush Background = new SolidColorBrush(Color.FromArgb(255, 0x2B, 0x2B, 0x2B));
    private static readonly Pen Tick = new Pen(new SolidColorBrush(Color.FromArgb(255, 0x8A, 0x8A, 0x8A)), 1);
    private static readonly Typeface Font = new(FontFamily.Default);

    static Ruler() => AffectsRender<Ruler>(ViewportProperty, OrientationProperty, OriginProperty);

    public Viewport? Viewport
    {
        get => GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public double Origin
    {
        get => GetValue(OriginProperty);
        set => SetValue(OriginProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ViewportProperty)
        {
            if (change.GetOldValue<Viewport?>() is { } old)
            {
                old.Changed -= OnViewportChanged;
            }

            if (change.GetNewValue<Viewport?>() is { } viewport)
            {
                viewport.Changed += OnViewportChanged;
            }
        }
    }

    private void OnViewportChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Background, new Rect(Bounds.Size));
        if (Viewport is not { } viewport)
        {
            return;
        }

        var horizontal = Orientation == Orientation.Horizontal;
        var length = horizontal ? Bounds.Width : Bounds.Height;
        var offset = (horizontal ? viewport.OffsetX : viewport.OffsetY) + Origin;
        var zoom = viewport.Zoom;
        var major = Steps.FirstOrDefault(s => s * zoom >= 60, Steps[^1]);
        var minor = major / 10.0 * zoom >= 6 ? major / 10.0 : major / 2.0;
        var first = Math.Floor(-offset / zoom / minor) * minor;
        for (var value = first; (value * zoom) + offset <= length; value += minor)
        {
            var position = Math.Round((value * zoom) + offset) + 0.5;
            var isMajor = Math.Abs(value % major) < 1e-6;
            var size = isMajor ? Thickness : Thickness * 0.3;
            if (horizontal)
            {
                context.DrawLine(Tick, new Point(position, Thickness - size), new Point(position, Thickness));
            }
            else
            {
                context.DrawLine(Tick, new Point(Thickness - size, position), new Point(Thickness, position));
            }

            if (isMajor)
            {
                var text = new FormattedText(((int)Math.Round(value)).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, Font, 10, Tick.Brush);
                if (horizontal)
                {
                    context.DrawText(text, new Point(position + 3, 1));
                }
                else
                {
                    using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(1, position - 3)))
                    {
                        context.DrawText(text, default);
                    }
                }
            }
        }
    }
}
