using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Controls;

/// <summary>
/// The horizontal scroll bar of the timeline: the whole project from left to right, the part on screen as the handle and
/// the playhead as a red mark. Dragging the handle scrolls; pressing elsewhere jumps there.
/// </summary>
public sealed class TimelineScrollBar : Control
{
    private const double ShortestHandle = 28;

    public static readonly StyledProperty<VideoDocumentViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<TimelineScrollBar, VideoDocumentViewModel?>(nameof(ViewModel));

    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<TimelineScrollBar, IBrush?>(nameof(Track));

    public static readonly StyledProperty<IBrush?> HandleProperty = AvaloniaProperty.Register<TimelineScrollBar, IBrush?>(nameof(Handle));

    private static readonly IBrush PlayheadMark = new SolidColorBrush(Color.FromRgb(230, 70, 60));

    /// <summary>Where the drag started: pointer, view origin and what the whole width stood for.</summary>
    private (double X, MediaTime Origin, double Content)? _drag;

    static TimelineScrollBar() => AffectsRender<TimelineScrollBar>(TrackProperty, HandleProperty);

    public VideoDocumentViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public IBrush? Handle
    {
        get => GetValue(HandleProperty);
        set => SetValue(HandleProperty, value);
    }

    /// <summary>The part of the bar that stands for what is on screen.</summary>
    public Rect HandleBounds
    {
        get
        {
            if (ViewModel is not { Viewport: var viewport })
            {
                return default;
            }

            var width = Math.Clamp(viewport.VisibleSeconds / viewport.ContentSeconds * Bounds.Width, ShortestHandle, Math.Max(ShortestHandle, Bounds.Width));
            var x = Math.Clamp(viewport.Origin.TotalSeconds / viewport.ContentSeconds * Bounds.Width, 0, Math.Max(0, Bounds.Width - width));
            return new Rect(x, 2, width, Math.Max(0, Bounds.Height - 4));
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Track ?? Brushes.Transparent, new Rect(Bounds.Size));
        if (ViewModel is not { Viewport: var viewport } viewModel)
        {
            return;
        }

        context.DrawRectangle(Handle, null, new RoundedRect(HandleBounds, 4));
        var playhead = viewModel.Playhead.TotalSeconds / viewport.ContentSeconds * Bounds.Width;
        context.FillRectangle(PlayheadMark, new Rect(playhead - 1, 0, 2, Bounds.Height));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ViewModelProperty)
        {
            return;
        }

        if (change.GetOldValue<VideoDocumentViewModel?>() is { } old)
        {
            old.PropertyChanged -= OnViewModelChanged;
            old.Viewport.Changed -= OnViewportChanged;
        }

        if (change.GetNewValue<VideoDocumentViewModel?>() is { } viewModel)
        {
            viewModel.PropertyChanged += OnViewModelChanged;
            viewModel.Viewport.Changed += OnViewportChanged;
        }

        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ViewModel = null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (ViewModel is not { Viewport: var viewport } || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Bounds.Width <= 0)
        {
            return;
        }

        var x = e.GetPosition(this).X;
        var content = viewport.ContentSeconds;
        var handle = HandleBounds;
        if (x < handle.Left || x > handle.Right)
        {
            viewport.ScrollTo(MediaTime.FromSeconds(x / Bounds.Width * content - viewport.VisibleSeconds / 2));
        }

        viewport.IsHeld = true;
        _drag = (x, viewport.Origin, content);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (ViewModel is not { Viewport: var viewport } || _drag is not { } drag)
        {
            return;
        }

        var seconds = drag.Origin.TotalSeconds + (e.GetPosition(this).X - drag.X) / Bounds.Width * drag.Content;
        viewport.ScrollTo(MediaTime.FromSeconds(Math.Min(seconds, Math.Max(0, drag.Content - viewport.VisibleSeconds))));
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
        if (ViewModel is { } viewModel)
        {
            viewModel.Viewport.IsHeld = false;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
    }

    private void OnViewportChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VideoDocumentViewModel.Playhead))
        {
            InvalidateVisual();
        }
    }
}
