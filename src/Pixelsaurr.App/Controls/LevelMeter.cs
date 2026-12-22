using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Pixelsaurr.App.Controls;

/// <summary>
/// Microphone level on a decibel scale from 0 to 1. The background marks where it is too quiet, right and too loud, and
/// the bar takes the colour of the zone it reaches.
/// </summary>
public sealed class LevelMeter : Control
{
    /// <summary>Where the zones start on the scale: -30 dB and -6 dB of a -60 dB range.</summary>
    private const double GoodFrom = 0.5;
    private const double LoudFrom = 0.9;

    public static readonly StyledProperty<double> LevelProperty = AvaloniaProperty.Register<LevelMeter, double>(nameof(Level));

    private static readonly Color Quiet = Color.FromRgb(214, 160, 40);
    private static readonly Color Good = Color.FromRgb(60, 170, 90);
    private static readonly Color Loud = Color.FromRgb(214, 70, 60);

    static LevelMeter() => AffectsRender<LevelMeter>(LevelProperty);

    public double Level
    {
        get => GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        using var rounded = context.PushClip(new RoundedRect(new Rect(Bounds.Size), 3));
        foreach (var (from, to, color) in new[] { (0.0, GoodFrom, Quiet), (GoodFrom, LoudFrom, Good), (LoudFrom, 1.0, Loud) })
        {
            context.FillRectangle(new SolidColorBrush(color, 0.25), new Rect(from * width, 0, (to - from) * width, height));
        }

        var level = Math.Clamp(Level, 0, 1);
        var fill = level >= LoudFrom ? Loud : level >= GoodFrom ? Good : Quiet;
        context.FillRectangle(new SolidColorBrush(fill), new Rect(0, 0, level * width, height));
    }
}
