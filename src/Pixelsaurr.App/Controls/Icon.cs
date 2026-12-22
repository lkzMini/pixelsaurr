using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Pixelsaurr.App.Controls;

/// <summary>A line icon drawn in the inherited text colour. <see cref="Kind"/> is a name of <see cref="IconData"/> (docs/DESIGN.md).</summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<object?> KindProperty = AvaloniaProperty.Register<Icon, object?>(nameof(Kind));

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();

    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 18);

    static Icon()
    {
        AffectsRender<Icon>(KindProperty, ForegroundProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public object? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Kind?.ToString() is not { } name || IconData.Find(name) is not { } icon)
        {
            return;
        }

        var scale = Size / 24;
        var origin = new Point((Bounds.Width - Size) / 2, (Bounds.Height - Size) / 2);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(origin.X, origin.Y)))
        {
            var pen = new Pen(Foreground, 1.7, icon.Dashed ? new DashStyle([2, 1.6], 0) : null, PenLineCap.Round, PenLineJoin.Round);
            context.DrawGeometry(icon.Filled ? Foreground : null, pen, icon.Geometry);
        }
    }
}
