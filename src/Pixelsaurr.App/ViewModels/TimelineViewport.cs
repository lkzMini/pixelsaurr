using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Zoom and scroll of the timeline: time to horizontal pixels, and how far the tracks are scrolled. The model never sees these doubles.</summary>
public sealed class TimelineViewport
{
    /// <summary>What one press of + or − does to the scale.</summary>
    public const double ZoomStep = 2;

    public const double PixelsPerFrameAtClosest = 48;

    /// <summary>Room left after the last clip when the whole project is shown.</summary>
    private const double EndMargin = 1.05;
    private const double ShortestShownSeconds = 10;

    public event EventHandler? Changed;

    public double PixelsPerSecond { get; private set; } = 80;

    /// <summary>The closest zoom: set from the frame rate, so single frames can be told apart.</summary>
    public double ClosestPixelsPerSecond { get; init; } = 30 * PixelsPerFrameAtClosest;

    /// <summary>Width of the track area.</summary>
    public double Width { get; private set; } = 800;

    /// <summary>Length of the project in seconds.</summary>
    public double Duration { get; private set; }

    /// <summary>The scroll bar is being dragged: the view does not follow the playhead meanwhile.</summary>
    public bool IsHeld { get; set; }

    private double FitPixelsPerSecond =>
        Math.Min(ClosestPixelsPerSecond, Math.Max(Width, 50) / Math.Max(Duration * EndMargin, ShortestShownSeconds));

    public double VisibleSeconds => Width / PixelsPerSecond;

    /// <summary>What the horizontal scroll bar stands for: the project, or further if the view is already past its end.</summary>
    public double ContentSeconds =>
        Math.Max(Duration * EndMargin, Origin > MediaTime.Zero ? Origin.TotalSeconds + VisibleSeconds : 0);

    public bool CanScrollHorizontally => ContentSeconds > VisibleSeconds + 0.001;

    /// <summary>Time at the left edge of the track area.</summary>
    public MediaTime Origin { get; private set; }

    /// <summary>Pixels of track rows scrolled out above the view.</summary>
    public double VerticalOffset { get; private set; }

    public double ContentHeight { get; private set; }

    public double ViewHeight { get; private set; }

    public double MaxVerticalOffset => Math.Max(0, ContentHeight - ViewHeight);

    public void SetVerticalExtent(double contentHeight, double viewHeight)
    {
        if (contentHeight == ContentHeight && viewHeight == ViewHeight)
        {
            return;
        }

        ContentHeight = contentHeight;
        ViewHeight = viewHeight;
        VerticalOffset = Math.Clamp(VerticalOffset, 0, MaxVerticalOffset);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ScrollVerticallyTo(double offset)
    {
        offset = Math.Clamp(offset, 0, MaxVerticalOffset);
        if (offset == VerticalOffset)
        {
            return;
        }

        VerticalOffset = offset;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public double ToX(MediaTime time) => (time - Origin).TotalSeconds * PixelsPerSecond;

    public MediaTime ToTime(double x) => Origin + MediaTime.FromSeconds(x / PixelsPerSecond);

    /// <summary>Time span of <paramref name="pixels"/> on screen (snap thresholds, minimum drag distances).</summary>
    public MediaTime SpanOf(double pixels) => MediaTime.FromSeconds(pixels / PixelsPerSecond);

    public void SetHorizontalExtent(MediaTime duration, double width)
    {
        if (duration.TotalSeconds == Duration && width == Width)
        {
            return;
        }

        Duration = duration.TotalSeconds;
        Width = width;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Zooms by <paramref name="factor"/> keeping the time under <paramref name="anchorX"/> where it is.</summary>
    public void ZoomAt(double factor, double anchorX)
    {
        var anchor = ToTime(anchorX);
        Scale(factor);
        Origin = MediaTime.Max(MediaTime.Zero, anchor - SpanOf(anchorX));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Zooms by <paramref name="factor"/> and puts <paramref name="time"/> in the middle of the view.</summary>
    public void ZoomAround(double factor, MediaTime time)
    {
        Scale(factor);
        Origin = MediaTime.Max(MediaTime.Zero, time - SpanOf(Width / 2));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ScrollByPixels(double pixels) => ScrollTo(Origin + MediaTime.FromSeconds(pixels / PixelsPerSecond));

    public void ScrollTo(MediaTime origin)
    {
        Origin = MediaTime.Max(MediaTime.Zero, origin);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows the whole project, from its start.</summary>
    public void Fit()
    {
        PixelsPerSecond = FitPixelsPerSecond;
        Origin = MediaTime.Zero;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Keeps a moving <paramref name="time"/> in view a page at a time: when it leaves by the right the view jumps so it
    /// is near the left, and the other way round when going backwards.
    /// </summary>
    public void Follow(MediaTime time)
    {
        var x = ToX(time);
        if (!IsHeld && (x < 0 || x > Width - 16))
        {
            ScrollTo(time - SpanOf(Width * (x < 0 ? 0.9 : 0.1)));
        }
    }

    // Out to half the size of the whole project; a view already further out (clips were deleted) does not jump in.
    private void Scale(double factor) => PixelsPerSecond = Math.Clamp(
        PixelsPerSecond * factor, Math.Min(FitPixelsPerSecond / 2, PixelsPerSecond), ClosestPixelsPerSecond);
}
