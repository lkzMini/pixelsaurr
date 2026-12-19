using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Lienzo.App.ViewModels;
using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;

namespace Lienzo.App.Controls;

/// <summary>The timeline: ruler, track rows with their clips, and the playhead. Clicking or dragging on the ruler or an empty spot moves the playhead.</summary>
public sealed class TimelineCanvas : Control
{
    public const double HeaderWidth = 112;
    public const double RulerHeight = 26;
    public const double VideoTrackHeight = 58;
    public const double AudioTrackHeight = 42;

    public static readonly StyledProperty<VideoDocumentViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<TimelineCanvas, VideoDocumentViewModel?>(nameof(ViewModel));

    private static readonly IBrush Background = new SolidColorBrush(Color.FromRgb(30, 30, 33));
    private static readonly IBrush LaneA = new SolidColorBrush(Color.FromRgb(38, 38, 42));
    private static readonly IBrush LaneB = new SolidColorBrush(Color.FromRgb(33, 33, 37));
    private static readonly IBrush HeaderBrush = new SolidColorBrush(Color.FromRgb(46, 46, 52));
    private static readonly IBrush VideoClip = new SolidColorBrush(Color.FromRgb(58, 110, 170));
    private static readonly IBrush AudioClip = new SolidColorBrush(Color.FromRgb(52, 136, 96));
    private static readonly IBrush StillClip = new SolidColorBrush(Color.FromRgb(130, 92, 170));
    private static readonly IBrush MissingClip = new SolidColorBrush(Color.FromRgb(150, 60, 60));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(225, 225, 230));
    private static readonly IBrush DimText = new SolidColorBrush(Color.FromRgb(150, 150, 160));
    private static readonly IBrush PlayheadBrush = new SolidColorBrush(Color.FromRgb(240, 80, 70));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromRgb(70, 70, 78)), 1);
    private static readonly Typeface Face = new(FontFamily.Default);

    private bool _scrubbing;

    static TimelineCanvas()
    {
        AffectsRender<TimelineCanvas>(ViewModelProperty);
        FocusableProperty.OverrideDefaultValue<TimelineCanvas>(true);
    }

    public VideoDocumentViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>One displayed row: the track and where it is drawn.</summary>
    public readonly record struct Row(Track Track, double Top, double Height);

    private double TrackAreaWidth => Math.Max(0, Bounds.Width - HeaderWidth);

    /// <summary>Video tracks with the topmost layer first, then audio tracks.</summary>
    public IReadOnlyList<Row> Rows()
    {
        var rows = new List<Row>();
        if (ViewModel is not { } viewModel)
        {
            return rows;
        }

        var y = RulerHeight;
        foreach (var track in viewModel.Tracks.Where(t => t.Kind == TrackKind.Video).Reverse().Concat(viewModel.Tracks.Where(t => t.Kind == TrackKind.Audio)))
        {
            var height = track.Kind == TrackKind.Video ? VideoTrackHeight : AudioTrackHeight;
            rows.Add(new Row(track, y, height));
            y += height + 2;
        }

        return rows;
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, Math.Min(double.IsInfinity(availableSize.Height) ? 300 : availableSize.Height, 300));

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ViewModelProperty)
        {
            return;
        }

        if (change.GetOldValue<VideoDocumentViewModel?>() is { } old)
        {
            old.TimelineChanged -= OnModelChanged;
            old.PropertyChanged -= OnViewModelPropertyChanged;
            old.Viewport.Changed -= OnModelChanged;
        }

        if (change.GetNewValue<VideoDocumentViewModel?>() is { } viewModel)
        {
            viewModel.TimelineChanged += OnModelChanged;
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            viewModel.Viewport.Changed += OnModelChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ViewModel = null;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (ViewModel is { } viewModel && viewModel.Viewport is { } viewport && !_fitted && e.NewSize.Width > HeaderWidth + 50)
        {
            _fitted = true;
            viewport.Fit(viewModel.Project.Duration, TrackAreaWidth);
        }
    }

    private bool _fitted;

    private void OnModelChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VideoDocumentViewModel.Playhead) && ViewModel is { IsPlaying: true } playing)
        {
            playing.Viewport.Reveal(playing.Playhead, TrackAreaWidth);
        }

        if (e.PropertyName is nameof(VideoDocumentViewModel.Playhead) or nameof(VideoDocumentViewModel.Tracks))
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Background, bounds);
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var viewport = viewModel.Viewport;
        var area = new Rect(HeaderWidth, 0, TrackAreaWidth, bounds.Height);
        var rows = Rows();
        using (context.PushClip(area))
        {
            for (var i = 0; i < rows.Count; i++)
            {
                context.FillRectangle(i % 2 == 0 ? LaneA : LaneB, new Rect(HeaderWidth, rows[i].Top, area.Width, rows[i].Height));
            }

            DrawRuler(context, viewModel, area);
            foreach (var row in rows)
            {
                foreach (var clip in row.Track.Clips)
                {
                    var x0 = HeaderWidth + viewport.ToX(clip.Start);
                    var x1 = HeaderWidth + viewport.ToX(clip.End);
                    if (x1 < area.Left || x0 > area.Right)
                    {
                        continue;
                    }

                    DrawClip(context, viewModel, row, clip, x0, x1);
                }
            }

            var playheadX = HeaderWidth + viewport.ToX(viewModel.Playhead);
            context.DrawLine(new Pen(PlayheadBrush, 1.5), new Point(playheadX, 0), new Point(playheadX, bounds.Height));
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(new Point(playheadX - 6, 0), true);
                g.LineTo(new Point(playheadX + 6, 0));
                g.LineTo(new Point(playheadX, 10));
                g.EndFigure(true);
            }

            context.DrawGeometry(PlayheadBrush, null, head);
        }

        foreach (var row in rows)
        {
            context.FillRectangle(HeaderBrush, new Rect(0, row.Top, HeaderWidth - 2, row.Height));
            DrawText(context, row.Track.Name, new Point(8, row.Top + 6), 12, TextBrush, HeaderWidth - 16);
            DrawText(context, row.Track.Kind == TrackKind.Video ? "V" : "A", new Point(8, row.Top + row.Height - 20), 11, DimText, 30);
        }

        context.FillRectangle(HeaderBrush, new Rect(0, 0, HeaderWidth - 2, RulerHeight));
    }

    private static void DrawRuler(DrawingContext context, VideoDocumentViewModel viewModel, Rect area)
    {
        context.FillRectangle(HeaderBrush, new Rect(area.X, 0, area.Width, RulerHeight));
        var viewport = viewModel.Viewport;
        var step = NiceStepSeconds(viewport.PixelsPerSecond);
        var first = Math.Floor(viewport.Origin.TotalSeconds / step) * step;
        var last = viewport.ToTime(area.Width).TotalSeconds;
        for (var seconds = first; seconds <= last + step; seconds += step)
        {
            var x = HeaderWidth + viewport.ToX(MediaTime.FromSeconds(seconds));
            context.DrawLine(GridPen, new Point(x, RulerHeight - 8), new Point(x, RulerHeight));
            DrawText(context, FormatRuler(seconds, step), new Point(x + 3, 4), 10.5, DimText, 80);
        }
    }

    private static double NiceStepSeconds(double pixelsPerSecond)
    {
        double[] steps = [0.04, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600];
        return steps.FirstOrDefault(s => s * pixelsPerSecond >= 70, steps[^1]);
    }

    private static string FormatRuler(double seconds, double step)
    {
        var whole = (long)seconds;
        var fraction = seconds - whole;
        var text = $"{whole / 60}:{whole % 60:00}";
        return step < 1 ? text + "." + (int)Math.Round(fraction * 100) : text;
    }

    private static void DrawClip(DrawingContext context, VideoDocumentViewModel viewModel, Row row, Clip clip, double x0, double x1)
    {
        var media = viewModel.Project.FindMedia(clip.MediaId);
        var brush = media is null || !media.Exists
            ? MissingClip
            : media.Kind == MediaKind.Image ? StillClip : row.Track.Kind == TrackKind.Audio ? AudioClip : VideoClip;
        var rect = new Rect(x0, row.Top + 1, Math.Max(2, x1 - x0), row.Height - 2);
        context.DrawRectangle(brush, new Pen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), 1), rect, 3, 3);
        if (rect.Width > 24)
        {
            using (context.PushClip(rect.Deflate(2)))
            {
                DrawText(context, media?.Name ?? "?", new Point(rect.X + 5, rect.Y + 3), 11.5, TextBrush, rect.Width - 8);
            }
        }
    }

    private static void DrawText(DrawingContext context, string text, Point origin, double size, IBrush brush, double maxWidth)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush)
        {
            MaxTextWidth = Math.Max(1, maxWidth),
            MaxTextHeight = size * 1.4,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        context.DrawText(formatted, origin);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (ViewModel is not { } viewModel || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (point.X >= HeaderWidth)
        {
            _scrubbing = true;
            e.Pointer.Capture(this);
            viewModel.SeekTo(viewModel.Viewport.ToTime(point.X - HeaderWidth));
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (_scrubbing)
        {
            viewModel.SeekTo(viewModel.Viewport.ToTime(point.X - HeaderWidth));
            EdgeScroll(viewModel, point.X);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _scrubbing = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        if ((e.KeyModifiers & KeyModifiers.Control) != 0)
        {
            viewModel.Viewport.ZoomAt(e.Delta.Y > 0 ? 1.25 : 0.8, e.GetPosition(this).X - HeaderWidth);
        }
        else
        {
            var pixels = (e.Delta.X != 0 ? e.Delta.X : -e.Delta.Y) * -60;
            viewModel.Viewport.ScrollByPixels(pixels);
        }

        e.Handled = true;
    }

    private void EdgeScroll(VideoDocumentViewModel viewModel, double x)
    {
        if (x > Bounds.Width - 16)
        {
            viewModel.Viewport.ScrollByPixels(18);
        }
        else if (x < HeaderWidth + 16)
        {
            viewModel.Viewport.ScrollByPixels(-18);
        }
    }
}
