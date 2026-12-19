using Lienzo.Core.Timeline;

namespace Lienzo.App.ViewModels;

/// <summary>Maps timeline time to horizontal pixels: zoom and scroll of the timeline. The model never sees these doubles.</summary>
public sealed class TimelineViewport
{
    public const double MinPixelsPerSecond = 2;
    public const double MaxPixelsPerSecond = 6000;

    public event EventHandler? Changed;

    public double PixelsPerSecond { get; private set; } = 80;

    /// <summary>Time at the left edge of the track area.</summary>
    public MediaTime Origin { get; private set; }

    public double ToX(MediaTime time) => (time - Origin).TotalSeconds * PixelsPerSecond;

    public MediaTime ToTime(double x) => Origin + MediaTime.FromSeconds(x / PixelsPerSecond);

    /// <summary>Time span of <paramref name="pixels"/> on screen (snap thresholds, minimum drag distances).</summary>
    public MediaTime SpanOf(double pixels) => MediaTime.FromSeconds(pixels / PixelsPerSecond);

    /// <summary>Zooms by <paramref name="factor"/> keeping the time under <paramref name="anchorX"/> where it is.</summary>
    public void ZoomAt(double factor, double anchorX)
    {
        var anchor = ToTime(anchorX);
        PixelsPerSecond = Math.Clamp(PixelsPerSecond * factor, MinPixelsPerSecond, MaxPixelsPerSecond);
        Origin = MediaTime.Max(MediaTime.Zero, anchor - MediaTime.FromSeconds(anchorX / PixelsPerSecond));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ScrollByPixels(double pixels)
    {
        Origin = MediaTime.Max(MediaTime.Zero, Origin + MediaTime.FromSeconds(pixels / PixelsPerSecond));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows the whole <paramref name="duration"/> (at least ten seconds) in <paramref name="width"/> pixels.</summary>
    public void Fit(MediaTime duration, double width)
    {
        var seconds = Math.Max(duration.TotalSeconds * 1.05, 10);
        PixelsPerSecond = Math.Clamp(Math.Max(width, 50) / seconds, MinPixelsPerSecond, MaxPixelsPerSecond);
        Origin = MediaTime.Zero;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Scrolls just enough to keep <paramref name="time"/> visible in a view <paramref name="width"/> pixels wide.</summary>
    public void Reveal(MediaTime time, double width)
    {
        var x = ToX(time);
        if (x < 0)
        {
            ScrollByPixels(x - 20);
        }
        else if (x > width)
        {
            ScrollByPixels(x - width + 40);
        }
    }
}
