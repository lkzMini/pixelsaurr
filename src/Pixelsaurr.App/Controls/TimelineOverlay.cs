using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Media.Recording;

namespace Pixelsaurr.App.Controls;

/// <summary>
/// What moves over the timeline while playing and recording: the playhead and the take that grows. Apart from
/// <see cref="TimelineCanvas"/>, so that thirty times a second only this is drawn again and not every waveform.
/// </summary>
public sealed class TimelineOverlay : Control
{
    public static readonly StyledProperty<TimelineCanvas?> TimelineProperty =
        AvaloniaProperty.Register<TimelineOverlay, TimelineCanvas?>(nameof(Timeline));

    public static readonly StyledProperty<VideoDocumentViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<TimelineOverlay, VideoDocumentViewModel?>(nameof(ViewModel));

    private static readonly IBrush LiveFill = new SolidColorBrush(Color.FromRgb(160, 48, 48));
    private static readonly IBrush LiveWaiting = new SolidColorBrush(Color.FromArgb(150, 160, 48, 48));
    private static readonly IPen LiveBorder = new Pen(new SolidColorBrush(Color.FromRgb(255, 120, 110)), 2);
    private static readonly IPen LiveWave = new Pen(new SolidColorBrush(Color.FromRgb(255, 225, 220)), 1);

    private static readonly IBrush CutFill = new SolidColorBrush(Color.FromArgb(80, 255, 64, 48));
    private static readonly IPen CutBorder = new Pen(new SolidColorBrush(Color.FromArgb(180, 255, 100, 80)), 1);

    static TimelineOverlay()
    {
        AffectsRender<TimelineOverlay>(TimelineProperty, ViewModelProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<TimelineOverlay>(false);
    }

    public TimelineOverlay() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    /// <summary>The timeline underneath, which knows where each row is.</summary>
    public TimelineCanvas? Timeline
    {
        get => GetValue(TimelineProperty);
        set => SetValue(TimelineProperty, value);
    }

    public VideoDocumentViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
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
            old.PropertyChanged -= OnViewModelPropertyChanged;
            old.TimelineChanged -= OnMoved;
            old.Viewport.Changed -= OnMoved;
        }

        if (change.GetNewValue<VideoDocumentViewModel?>() is { } viewModel)
        {
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            viewModel.TimelineChanged += OnMoved;
            viewModel.Viewport.Changed += OnMoved;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ViewModel = null;
    }

    private void OnMoved(object? sender, EventArgs e) => InvalidateVisual();

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoDocumentViewModel.Playhead) or nameof(VideoDocumentViewModel.LiveTake) or nameof(VideoDocumentViewModel.Tracks)
            or nameof(VideoDocumentViewModel.SilencePreview))
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (ViewModel is not { } viewModel || Timeline is not { } timeline || Bounds.Width <= TimelineCanvas.HeaderWidth)
        {
            return;
        }

        var brush = this.ThemeBrush("Lz.Danger");
        using (context.PushClip(new Rect(TimelineCanvas.HeaderWidth, 0, Bounds.Width - TimelineCanvas.HeaderWidth, Bounds.Height)))
        {
            using (context.PushClip(new Rect(TimelineCanvas.HeaderWidth, TimelineCanvas.RulerHeight, Bounds.Width - TimelineCanvas.HeaderWidth, Math.Max(0, Bounds.Height - TimelineCanvas.RulerHeight))))
            {
                if (viewModel.LiveTake is { } take)
                {
                    foreach (var row in timeline.Rows().Where(r => r.Track == take.Track))
                    {
                        DrawLiveTake(context, viewModel, row, take);
                    }
                }
            }

            foreach (var pause in viewModel.SilencePreview)
            {
                var x0 = TimelineCanvas.HeaderWidth + viewModel.Viewport.ToX(pause.Start);
                var x1 = TimelineCanvas.HeaderWidth + viewModel.Viewport.ToX(pause.End);
                context.DrawRectangle(CutFill, CutBorder, new Rect(x0, 0, Math.Max(1, x1 - x0), Bounds.Height));
            }

            var playheadX = TimelineCanvas.HeaderWidth + viewModel.Viewport.ToX(viewModel.Playhead);
            context.DrawLine(new Pen(brush, 1.5), new Point(playheadX, 0), new Point(playheadX, Bounds.Height));
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(new Point(playheadX - 6, 0), true);
                g.LineTo(new Point(playheadX + 6, 0));
                g.LineTo(new Point(playheadX, 10));
                g.EndFigure(true);
            }

            context.DrawGeometry(brush, null, head);
        }
    }

    /// <summary>The take being recorded: red, growing to the right, with the sound captured so far.</summary>
    private void DrawLiveTake(DrawingContext context, VideoDocumentViewModel viewModel, TimelineCanvas.Row row, LiveTake take)
    {
        var x0 = TimelineCanvas.HeaderWidth + viewModel.Viewport.ToX(take.Start);
        var x1 = TimelineCanvas.HeaderWidth + viewModel.Viewport.ToX(take.Start + take.Duration);
        var rect = new Rect(x0, row.Top + 1, Math.Max(take.IsRecording ? 2 : 140, x1 - x0), row.Height - 2);
        context.DrawRectangle(take.IsRecording ? LiveFill : LiveWaiting, LiveBorder, rect, 3, 3);
        var top = rect.Y + TimelineCanvas.WaveformTop;
        var mid = (top + rect.Bottom - 2) / 2;
        var half = (rect.Bottom - 2 - top) / 2;
        var right = Math.Min(x1, Bounds.Width);
        for (var x = Math.Floor(Math.Max(x0, TimelineCanvas.HeaderWidth)); x < right; x += 1)
        {
            // Each pixel shows the loudest of the buckets it covers.
            var first = (int)(viewModel.Viewport.SpanOf(x - x0).TotalSeconds * VoiceRecorder.PeaksPerSecond);
            var last = (int)(viewModel.Viewport.SpanOf(x + 1 - x0).TotalSeconds * VoiceRecorder.PeaksPerSecond);
            var (low, high) = (0f, 0f);
            for (var i = Math.Max(0, first); i <= last && i < take.Peaks.Count; i++)
            {
                low = Math.Min(low, take.Peaks[i].Min);
                high = Math.Max(high, take.Peaks[i].Max);
            }

            context.DrawLine(LiveWave, new Point(x + 0.5, mid - high * half), new Point(x + 0.5, mid - low * half + 1));
        }

        using (context.PushClip(rect.Deflate(1)))
        {
            TimelineCanvas.DrawText(context, take.Label, new Point(Math.Max(rect.X, TimelineCanvas.HeaderWidth) + 5, rect.Y + 2), 12, Brushes.White, Math.Max(20, rect.Width - 8));
        }
    }
}
