using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Lienzo.App.Services;
using Lienzo.App.ViewModels;
using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;
using Lienzo.Media.Audio;
using Lienzo.Media.Library;
using Lienzo.Media.Recording;

namespace Lienzo.App.Controls;

/// <summary>The timeline: ruler, track rows with their clips, and the playhead. Clicking or dragging on the ruler or an empty spot moves the playhead.</summary>
public sealed class TimelineCanvas : Control
{
    public const double HeaderWidth = 256;

    /// <summary>Leaves what sits under the timeline aligned with the track area.</summary>
    public static readonly Thickness HeaderMargin = new(HeaderWidth, 0, 0, 0);
    public const double RulerHeight = 26;
    public const double VideoTrackHeight = 58;
    public const double AudioTrackHeight = 52;
    public const double RowSpacing = 2;
    private const double ThumbnailTop = 17;
    private const double WaveformTop = 17;
    public const double WheelRows = 40;
    private const double WheelZoom = 1.5;

    public static readonly StyledProperty<VideoDocumentViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<TimelineCanvas, VideoDocumentViewModel?>(nameof(ViewModel));

    private static readonly IBrush VideoClip = new SolidColorBrush(Color.FromRgb(58, 110, 170));
    private static readonly IBrush AudioClip = new SolidColorBrush(Color.FromRgb(52, 136, 96));
    private static readonly IBrush StillClip = new SolidColorBrush(Color.FromRgb(130, 92, 170));
    private static readonly IBrush MissingClip = new SolidColorBrush(Color.FromRgb(150, 60, 60));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(225, 225, 230));
    private static readonly IPen SelectedPen = new Pen(new SolidColorBrush(Color.FromRgb(255, 214, 90)), 2);
    private static readonly IPen WaveformPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 210, 255, 225)), 1);
    private static readonly IPen SilencedPen = new Pen(new SolidColorBrush(Color.FromArgb(60, 210, 255, 225)), 1);
    private static readonly IBrush DistortedBrush = new SolidColorBrush(Color.FromRgb(255, 72, 60));
    private static readonly IPen DistortedPen = new Pen(DistortedBrush, 1);
    private static readonly IBrush ImprovedBrush = new SolidColorBrush(Color.FromRgb(255, 214, 80));
    private static readonly IPen WaveformCenterPen = new Pen(new SolidColorBrush(Color.FromArgb(70, 220, 255, 230)), 1);
    private static readonly IBrush LiveFill = new SolidColorBrush(Color.FromRgb(160, 48, 48));
    private static readonly IBrush LiveWaiting = new SolidColorBrush(Color.FromArgb(150, 160, 48, 48));
    private static readonly IPen LiveBorder = new Pen(new SolidColorBrush(Color.FromRgb(255, 120, 110)), 2);
    private static readonly IPen LiveWave = new Pen(new SolidColorBrush(Color.FromRgb(255, 225, 220)), 1);
    private static readonly Typeface Face = new(FontFamily.Default);

    // Theme brushes, looked up on every render.
    private IBrush _laneA = Brushes.Transparent;
    private IBrush _laneB = Brushes.Transparent;
    private IBrush _headerBrush = Brushes.Transparent;
    private IBrush _headerText = Brushes.Transparent;
    private IBrush _dimText = Brushes.Transparent;
    private IBrush _playheadBrush = Brushes.Transparent;
    private IPen _gridPen = new Pen(Brushes.Transparent, 1);

    private const double EdgeGrab = 7;
    private const double DragThreshold = 4;

    private enum Drag
    {
        None,
        Scrub,
        Move,
        Trim,
        TransitionEdge,
    }

    private const double BlockHeight = 18;
    private const double CutRadius = 8;
    private static readonly IBrush TransitionFill = new SolidColorBrush(Color.FromArgb(225, 236, 236, 242));
    private static readonly IBrush TransitionInk = new SolidColorBrush(Color.FromRgb(30, 30, 38));
    private static readonly IBrush CutButton = new SolidColorBrush(Color.FromArgb(215, 24, 24, 30));
    private static readonly IPen CutButtonPen = new Pen(TransitionFill, 1.5);

    private readonly Dictionary<string, Bitmap> _images = [];
    private Drag _drag;
    private Point _pressPoint;
    private Guid _pressedClip;
    private bool _pressedWasSelected;
    private bool _pressedAdditive;
    private TrimEdge _trimEdge;
    private TransitionSpot _draggedTransition;
    private TransitionKind _dropKind;
    private TransitionSpot? _dropSpot;
    private (TimelineEdit Edit, MediaTime Applied)? _plan;

    static TimelineCanvas()
    {
        AffectsRender<TimelineCanvas>(ViewModelProperty);
        FocusableProperty.OverrideDefaultValue<TimelineCanvas>(true);
    }

    public TimelineCanvas() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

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

        var y = RulerHeight - viewModel.Viewport.VerticalOffset;
        foreach (var track in viewModel.Tracks.Where(t => t.Kind == TrackKind.Video).Reverse().Concat(viewModel.Tracks.Where(t => t.Kind == TrackKind.Audio)))
        {
            var height = track.Kind == TrackKind.Video ? VideoTrackHeight : AudioTrackHeight;
            rows.Add(new Row(track, y, height));
            y += height + RowSpacing;
        }

        return rows;
    }

    private void UpdateVerticalExtent()
    {
        if (ViewModel is { } viewModel && Bounds.Height > RulerHeight)
        {
            var content = viewModel.Tracks.Sum(t => (t.Kind == TrackKind.Video ? VideoTrackHeight : AudioTrackHeight) + RowSpacing);
            viewModel.Viewport.SetVerticalExtent(content, Bounds.Height - RulerHeight);
        }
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
        foreach (var image in _images.Values)
        {
            image.Dispose();
        }

        _images.Clear();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateVerticalExtent();
        if (ViewModel is { } viewModel)
        {
            viewModel.TimelineWidth = TrackAreaWidth;
            if (!_fitted && e.NewSize.Width > HeaderWidth + 50)
            {
                _fitted = true;
                viewModel.Viewport.Fit();
            }
        }
    }

    private bool _fitted;

    private void OnModelChanged(object? sender, EventArgs e)
    {
        UpdateVerticalExtent();
        InvalidateVisual();
    }

    private System.Collections.Immutable.ImmutableArray<Clip> ClipsToShow(Track track) =>
        _plan?.Edit.Changes.FirstOrDefault(c => c.Track == track)?.After ?? track.Clips;

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VideoDocumentViewModel.Playhead) && ViewModel is { IsPlaying: true } playing)
        {
            playing.Viewport.Follow(playing.Playhead);
        }

        if (e.PropertyName == nameof(VideoDocumentViewModel.LiveTake) && ViewModel is { } recording)
        {
            FollowLiveTake(recording);
            InvalidateVisual();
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
        _laneA = this.ThemeBrush("Lz.Panel");
        _laneB = this.ThemeBrush("Lz.Chrome");
        _headerBrush = this.ThemeBrush("Lz.Raised");
        _headerText = this.ThemeBrush("Lz.Text");
        _dimText = this.ThemeBrush("Lz.TextMuted");
        _playheadBrush = this.ThemeBrush("Lz.Danger");
        _gridPen = new Pen(this.ThemeBrush("Lz.Border"), 1);
        context.FillRectangle(this.ThemeBrush("Lz.Workspace"), bounds);
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var viewport = viewModel.Viewport;
        var area = new Rect(HeaderWidth, 0, TrackAreaWidth, bounds.Height);
        var rows = Rows();
        using (context.PushClip(area))
        {
            using (context.PushClip(new Rect(HeaderWidth, RulerHeight, area.Width, Math.Max(0, bounds.Height - RulerHeight))))
            {
                for (var i = 0; i < rows.Count; i++)
                {
                    context.FillRectangle(i % 2 == 0 ? _laneA : _laneB, new Rect(HeaderWidth, rows[i].Top, area.Width, rows[i].Height));
                }

                foreach (var row in rows)
                {
                    foreach (var clip in ClipsToShow(row.Track))
                    {
                        var x0 = HeaderWidth + viewport.ToX(clip.Start);
                        var x1 = HeaderWidth + viewport.ToX(clip.End);
                        if (x1 < area.Left || x0 > area.Right)
                        {
                            continue;
                        }

                        DrawClip(context, viewModel, row, clip, x0, x1);
                    }

                    DrawTransitions(context, viewModel, row);
                    if (viewModel.LiveTake is { } take && take.Track == row.Track)
                    {
                        DrawLiveTake(context, viewModel, row, take);
                    }
                }
            }

            DrawRuler(context, viewModel, area);

            var playheadX = HeaderWidth + viewport.ToX(viewModel.Playhead);
            context.DrawLine(new Pen(_playheadBrush, 1.5), new Point(playheadX, 0), new Point(playheadX, bounds.Height));
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(new Point(playheadX - 6, 0), true);
                g.LineTo(new Point(playheadX + 6, 0));
                g.LineTo(new Point(playheadX, 10));
                g.EndFigure(true);
            }

            context.DrawGeometry(_playheadBrush, null, head);
        }

        using (context.PushClip(new Rect(0, RulerHeight, HeaderWidth, Math.Max(0, bounds.Height - RulerHeight))))
        {
            foreach (var row in rows)
            {
                context.FillRectangle(_headerBrush, new Rect(0, row.Top, HeaderWidth - 2, row.Height));
                DrawText(context, row.Track.Name, new Point(8, row.Top + 6), 12, _headerText, HeaderWidth - 16);
                if (row.Track.Kind == TrackKind.Video)
                {
                    DrawIcon(context, "Video", new Point(8, row.Top + row.Height - 21), 14, _dimText);
                    DrawText(context, Localizer.Instance["Track_PictureKind"], new Point(27, row.Top + row.Height - 21), 11, _dimText, HeaderWidth - 34);
                }
            }
        }

        context.FillRectangle(_headerBrush, new Rect(0, 0, HeaderWidth - 2, RulerHeight));
    }

    private void DrawRuler(DrawingContext context, VideoDocumentViewModel viewModel, Rect area)
    {
        context.FillRectangle(_headerBrush, new Rect(area.X, 0, area.Width, RulerHeight));
        var viewport = viewModel.Viewport;
        if (DrawFrameMarks(context, viewModel, area))
        {
            return;
        }

        var step = NiceStepSeconds(viewport.PixelsPerSecond);
        var first = Math.Floor(viewport.Origin.TotalSeconds / step) * step;
        var last = viewport.ToTime(area.Width).TotalSeconds;
        for (var seconds = first; seconds <= last + step; seconds += step)
        {
            var x = HeaderWidth + viewport.ToX(MediaTime.FromSeconds(seconds));
            context.DrawLine(_gridPen, new Point(x, RulerHeight - 8), new Point(x, RulerHeight));
            DrawText(context, FormatRuler(seconds, step), new Point(x + 3, 4), 10.5, _dimText, 80);
        }
    }

    /// <summary>Close up, the ruler shows one mark per frame and labels them with their frame number. False when too far for that.</summary>
    private bool DrawFrameMarks(DrawingContext context, VideoDocumentViewModel viewModel, Rect area)
    {
        var viewport = viewModel.Viewport;
        var rate = viewModel.Rate;
        var frameWidth = viewport.PixelsPerSecond / rate.Value;
        if (frameWidth < 24)
        {
            return false;
        }

        int[] steps = [1, 2, 5, 10];
        var every = steps.FirstOrDefault(s => s * frameWidth >= 70, steps[^1]);
        var last = rate.TimeToFrame(viewport.ToTime(area.Width)) + 1;
        for (var frame = rate.TimeToFrame(viewport.Origin); frame <= last; frame++)
        {
            var time = rate.FrameToTime(frame);
            var x = HeaderWidth + viewport.ToX(time);
            var labelled = frame % every == 0;
            context.DrawLine(_gridPen, new Point(x, RulerHeight - (labelled ? 9 : 4)), new Point(x, RulerHeight));
            if (labelled)
            {
                DrawText(context, rate.Timecode(time)[3..], new Point(x + 3, 4), 10.5, _dimText, 80);
            }
        }

        return true;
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

    private void DrawClip(DrawingContext context, VideoDocumentViewModel viewModel, Row row, Clip clip, double x0, double x1)
    {
        var media = viewModel.Project.FindMedia(clip.MediaId);
        var brush = media is null || !media.Exists
            ? MissingClip
            : media.Kind == MediaKind.Image ? StillClip : row.Track.Kind == TrackKind.Audio ? AudioClip : VideoClip;
        var rect = new Rect(x0, row.Top + 1, Math.Max(2, x1 - x0), row.Height - 2);
        var selected = viewModel.SelectedClips.Contains(clip.Id);
        var dragged = _plan is not null && _drag == Drag.Move && _plan.Value.Edit.ResultingClipIds.Contains(clip.Id);
        context.DrawRectangle(brush, selected ? SelectedPen : new Pen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), 1), rect, 3, 3);
        if (media is { Kind: MediaKind.Video } && row.Track.Kind == TrackKind.Video && media.Exists && viewModel.FilmstripOf(media) is { } strip)
        {
            DrawThumbnails(context, viewModel, clip, rect, strip);
        }

        var sound = row.Track.Kind == TrackKind.Audio ? viewModel.SoundOf(row.Track, clip) : null;
        if (sound is not null)
        {
            DrawWaveform(context, viewModel, clip, rect, sound);
        }

        if (dragged)
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), null, rect, 3, 3);
        }

        if (rect.Width > 24)
        {
            using (context.PushClip(rect.Deflate(2)))
            {
                // What is special about the sound goes by the name, where it stays on screen and hides no drawing.
                var note = sound is null ? null : sound.IsSilenced ? "Sound_Silenced" : sound.Compares ? "Sound_Comparing" : null;
                var x = note is null ? rect.X : Math.Max(rect.X, HeaderWidth);
                var name = media?.Name ?? "?";
                var label = note is null ? name : $"{name} · {Localizer.Instance[note]}";
                DrawText(context, label, new Point(x + 5, rect.Y + 3), 11.5, TextBrush, Math.Max(20, rect.Right - x - 8));
            }
        }
    }

    /// <summary>Where the block of a transition is drawn: along the bottom of its video row.</summary>
    private static Rect BlockOf(VideoDocumentViewModel viewModel, Row row, AppliedTransition transition)
    {
        var x0 = HeaderWidth + viewModel.Viewport.ToX(transition.Start);
        var width = Math.Max(14, viewModel.Viewport.ToX(transition.End) - viewModel.Viewport.ToX(transition.Start));
        return new Rect(x0, row.Top + row.Height - BlockHeight - 2, width, BlockHeight);
    }

    /// <summary>The cuts that have no transition yet and are wide enough to offer one, with the centre of the "+" button.</summary>
    private static IEnumerable<(TransitionSpot Spot, Point Center)> CutButtons(VideoDocumentViewModel viewModel, Row row)
    {
        if (row.Track.Kind != TrackKind.Video)
        {
            yield break;
        }

        var clips = row.Track.Clips;
        for (var i = 1; i < clips.Length; i++)
        {
            var (before, after) = (clips[i - 1], clips[i]);
            if (before.End == after.Start && after.TransitionIn is null
                && viewModel.Viewport.ToX(before.End) - viewModel.Viewport.ToX(before.Start) > CutRadius * 3
                && viewModel.Viewport.ToX(after.End) - viewModel.Viewport.ToX(after.Start) > CutRadius * 3)
            {
                yield return (new TransitionSpot(after.Id, TransitionEdge.In),
                    new Point(HeaderWidth + viewModel.Viewport.ToX(after.Start), row.Top + row.Height - CutRadius - 3));
            }
        }
    }

    private void DrawTransitions(DrawingContext context, VideoDocumentViewModel viewModel, Row row)
    {
        if (row.Track.Kind != TrackKind.Video)
        {
            return;
        }

        foreach (var transition in Lienzo.Core.Timeline.Transitions.On(ClipsToShow(row.Track), viewModel.Rate))
        {
            var rect = BlockOf(viewModel, row, transition);
            var selected = viewModel.SelectedTransition is { } spot && spot.ClipId == transition.ClipId && spot.Edge == transition.Edge;
            context.DrawRectangle(TransitionFill, selected ? SelectedPen : null, rect, 3, 3);
            var icon = transition.Kind switch
            {
                TransitionKind.FadeBlack => "FadeBlack",
                TransitionKind.FadeWhite => "FadeWhite",
                _ => "Dissolve",
            };
            using (context.PushClip(rect))
            {
                DrawIcon(context, icon, new Point(rect.Center.X - 7, rect.Y + 2), 14, TransitionInk);
            }
        }

        foreach (var (_, center) in CutButtons(viewModel, row))
        {
            context.DrawEllipse(CutButton, CutButtonPen, center, CutRadius, CutRadius);
            context.DrawLine(CutButtonPen, center - new Point(4, 0), center + new Point(4, 0));
            context.DrawLine(CutButtonPen, center - new Point(0, 4), center + new Point(0, 4));
        }

        if (_dropSpot is { } drop && row.Track.Clips.FirstOrDefault(c => c.Id == drop.ClipId) is { } target)
        {
            var x = HeaderWidth + viewModel.Viewport.ToX(drop.Edge == TransitionEdge.In ? target.Start : target.End);
            context.DrawRectangle(null, SelectedPen, new Rect(x - 7, row.Top + 1, 14, row.Height - 2), 3, 3);
        }
    }

    private (Row Row, AppliedTransition Transition, Rect Rect)? TransitionUnder(Point point)
    {
        if (ViewModel is not { } viewModel)
        {
            return null;
        }

        foreach (var row in Rows().Where(r => r.Track.Kind == TrackKind.Video))
        {
            foreach (var transition in Lienzo.Core.Timeline.Transitions.On(row.Track, viewModel.Rate))
            {
                var rect = BlockOf(viewModel, row, transition);
                if (rect.Inflate(2).Contains(point))
                {
                    return (row, transition, rect);
                }
            }
        }

        return null;
    }

    private TransitionSpot? CutButtonUnder(Point point)
    {
        if (ViewModel is not { } viewModel)
        {
            return null;
        }

        foreach (var row in Rows())
        {
            foreach (var (spot, center) in CutButtons(viewModel, row))
            {
                if (Math.Abs(point.X - center.X) <= CutRadius + 1 && Math.Abs(point.Y - center.Y) <= CutRadius + 1)
                {
                    return spot;
                }
            }
        }

        return null;
    }

    /// <summary>Shows where a transition dragged from the toolbar would land; false when it cannot go there.</summary>
    public bool PreviewDrop(TransitionKind kind, Point point)
    {
        _dropKind = kind;
        _dropSpot = null;
        if (ViewModel is { } viewModel && RowAt(point.Y) is { Track.Kind: TrackKind.Video } row && point.X > HeaderWidth)
        {
            var best = 40.0;
            foreach (var clip in row.Track.Clips)
            {
                foreach (var (edge, time) in new[] { (TransitionEdge.In, clip.Start), (TransitionEdge.Out, clip.End) })
                {
                    var distance = Math.Abs(HeaderWidth + viewModel.Viewport.ToX(time) - point.X);
                    var spot = new TransitionSpot(clip.Id, edge);
                    if (distance < best && viewModel.CanPlaceTransition(kind, spot))
                    {
                        best = distance;
                        _dropSpot = spot;
                    }
                }
            }
        }

        InvalidateVisual();
        return _dropSpot is not null;
    }

    public void Drop(Point point)
    {
        if (PreviewDrop(_dropKind, point) && _dropSpot is { } spot)
        {
            ViewModel?.PlaceTransition(_dropKind, spot);
        }
        else if (ViewModel is { } viewModel && Bounds.WithX(0).WithY(0).Contains(point))
        {
            viewModel.TimelineNotice = Localizer.Instance[_dropKind == TransitionKind.CrossDissolve ? "Transition_NeedsCut" : "Transition_NoPlace"];
        }

        CancelDrop();
    }

    public void CancelDrop()
    {
        _dropSpot = null;
        InvalidateVisual();
    }

    /// <summary>The take being recorded: red, growing to the right, with the sound captured so far.</summary>
    private void DrawLiveTake(DrawingContext context, VideoDocumentViewModel viewModel, Row row, LiveTake take)
    {
        var x0 = HeaderWidth + viewModel.Viewport.ToX(take.Start);
        var x1 = HeaderWidth + viewModel.Viewport.ToX(take.Start + take.Duration);
        var rect = new Rect(x0, row.Top + 1, Math.Max(take.IsRecording ? 2 : 140, x1 - x0), row.Height - 2);
        context.DrawRectangle(take.IsRecording ? LiveFill : LiveWaiting, LiveBorder, rect, 3, 3);
        var top = rect.Y + WaveformTop;
        var mid = (top + rect.Bottom - 2) / 2;
        var half = (rect.Bottom - 2 - top) / 2;
        var right = Math.Min(x1, HeaderWidth + TrackAreaWidth);
        for (var x = Math.Floor(Math.Max(x0, HeaderWidth)); x < right; x += 1)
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
            DrawText(context, take.Label, new Point(Math.Max(rect.X, HeaderWidth) + 5, rect.Y + 2), 12, Brushes.White, Math.Max(20, rect.Width - 8));
        }
    }

    /// <summary>Brings the row and the growing end of the take into view.</summary>
    private void FollowLiveTake(VideoDocumentViewModel viewModel)
    {
        if (viewModel.LiveTake is not { } take)
        {
            return;
        }

        viewModel.Viewport.Follow(take.Start + take.Duration);
        if (Rows().Where(r => r.Track == take.Track).Select(r => (Row?)r).FirstOrDefault() is { } row)
        {
            var below = row.Top + row.Height - Bounds.Height;
            if (below > 0)
            {
                viewModel.TimelineScroll += below;
            }
            else if (row.Top < RulerHeight)
            {
                viewModel.TimelineScroll -= RulerHeight - row.Top;
            }
        }
    }

    private void DrawThumbnails(DrawingContext context, VideoDocumentViewModel viewModel, Clip clip, Rect rect, Filmstrip strip)
    {
        var image = ImageOf(strip);
        var tileHeight = rect.Height - ThumbnailTop - 2;
        var tileWidth = Math.Max(8, strip.TileWidth * tileHeight / strip.TileHeight);
        var visible = new Rect(Math.Max(rect.Left, HeaderWidth), rect.Top, rect.Right - Math.Max(rect.Left, HeaderWidth), rect.Height);
        using (context.PushClip(new Rect(rect.X + 1, rect.Y + ThumbnailTop, rect.Width - 2, tileHeight)))
        {
            var first = Math.Floor((visible.Left - rect.Left) / tileWidth);
            for (var x = rect.Left + first * tileWidth; x < visible.Right && x < rect.Right; x += tileWidth)
            {
                var sourceTime = clip.SourceIn + viewModel.Viewport.SpanOf(x + tileWidth / 2 - rect.Left);
                var tile = strip.TileAt(sourceTime);
                context.DrawImage(image, new Rect(tile * strip.TileWidth, 0, strip.TileWidth, strip.TileHeight),
                    new Rect(x, rect.Y + ThumbnailTop, tileWidth, tileHeight));
            }
        }
    }

    /// <summary>
    /// The sound of a clip as it will be heard. Heights follow the square root of the level, so that soft things (the
    /// noise between words) can be seen; red is what will be distorted. A silenced row shows a flat line over a ghost of
    /// the file, and while the original is being compared the improved sound is drawn as an outline.
    /// </summary>
    private void DrawWaveform(DrawingContext context, VideoDocumentViewModel viewModel, Clip clip, Rect rect, ClipSound sound)
    {
        var top = rect.Y + WaveformTop;
        var height = rect.Bottom - 2 - top;
        var left = Math.Max(rect.Left + 1, HeaderWidth);
        var right = Math.Min(rect.Right - 1, HeaderWidth + TrackAreaWidth);
        if (height < 4 || right <= left)
        {
            return;
        }

        var mid = top + height / 2;
        var half = height / 2 - 1;
        double Y(float level) => mid - Math.CopySign(Math.Sqrt(Math.Abs(level)), level) * half;
        using (context.PushClip(new Rect(rect.X + 1, top, Math.Max(0, rect.Width - 2), height)))
        {
            context.DrawLine(WaveformCenterPen, new Point(left, mid), new Point(right, mid));
            for (var x = Math.Floor(left); x < right; x += 1)
            {
                var from = clip.Start + viewModel.Viewport.SpanOf(x - rect.Left);
                var to = clip.Start + viewModel.Viewport.SpanOf(x + 1 - rect.Left);
                if (sound.IsSilenced)
                {
                    var ghost = sound.Untouched(from, to);
                    context.DrawLine(SilencedPen, new Point(x + 0.5, Y(ghost.High)), new Point(x + 0.5, Y(ghost.Low)));
                    continue;
                }

                var heard = sound.Heard(from, to);
                var red = heard.Distortion != Distortion.None;
                context.DrawLine(red ? DistortedPen : WaveformPen, new Point(x + 0.5, Y(heard.High)), new Point(x + 0.5, Y(heard.Low)));
                if (red)
                {
                    context.FillRectangle(DistortedBrush, new Rect(x, top, 1, 3));
                }

                if (sound.Compares)
                {
                    var improved = sound.Improved(from, to);
                    context.FillRectangle(ImprovedBrush, new Rect(x, Y(improved.High) - 1, 1, 1.5));
                    context.FillRectangle(ImprovedBrush, new Rect(x, Y(improved.Low), 1, 1.5));
                }
            }
        }
    }

    private static void DrawIcon(DrawingContext context, string name, Point origin, double size, IBrush brush)
    {
        if (IconData.Find(name) is { } icon)
        {
            using (context.PushTransform(Matrix.CreateScale(size / 24, size / 24) * Matrix.CreateTranslation(origin.X, origin.Y)))
            {
                context.DrawGeometry(null, new Pen(brush, 1.7, null, PenLineCap.Round, PenLineJoin.Round), icon.Geometry);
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

    private Bitmap ImageOf(Filmstrip strip)
    {
        if (!_images.TryGetValue(strip.Path, out var image))
        {
            image = new Bitmap(strip.Path);
            _images[strip.Path] = image;
        }

        return image;
    }

    private (Row Row, Clip Clip)? ClipAt(Point point)
    {
        if (ViewModel is not { } viewModel)
        {
            return null;
        }

        foreach (var row in Rows())
        {
            if (point.Y < row.Top || point.Y > row.Top + row.Height)
            {
                continue;
            }

            foreach (var clip in row.Track.Clips)
            {
                var x0 = HeaderWidth + viewModel.Viewport.ToX(clip.Start);
                var x1 = HeaderWidth + viewModel.Viewport.ToX(clip.End);
                if (point.X >= x0 - 2 && point.X <= x1 + 2)
                {
                    return (row, clip);
                }
            }
        }

        return null;
    }

    private Row? RowAt(double y) => Rows().Where(r => y > RulerHeight && y >= r.Top && y <= r.Top + r.Height + 2).Select(r => (Row?)r).FirstOrDefault();

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var point = e.GetPosition(this);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsRightButtonPressed)
        {
            SelectForMenu(viewModel, point);
            return;
        }

        if (!buttons.IsLeftButtonPressed || point.X < HeaderWidth)
        {
            return;
        }

        e.Pointer.Capture(this);
        e.Handled = true;
        _pressPoint = point;
        if (point.Y > RulerHeight && CutButtonUnder(point) is { } cut)
        {
            viewModel.PlaceTransition(TransitionKind.CrossDissolve, cut);
            return;
        }

        if (point.Y > RulerHeight && TransitionUnder(point) is { } block)
        {
            var spot = new TransitionSpot(block.Transition.ClipId, block.Transition.Edge);
            viewModel.SelectTransition(spot);
            var onStart = point.X - block.Rect.Left <= EdgeGrab && (block.Transition.IsCut || block.Transition.Edge == TransitionEdge.Out);
            var onEnd = block.Rect.Right - point.X <= EdgeGrab && (block.Transition.IsCut || block.Transition.Edge == TransitionEdge.In);
            if (onStart || onEnd)
            {
                _drag = Drag.TransitionEdge;
                _draggedTransition = spot;
            }

            return;
        }

        if (point.Y > RulerHeight && ClipAt(point) is { } hit)
        {
            _pressedClip = hit.Clip.Id;
            _pressedAdditive = (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) != 0;
            _pressedWasSelected = viewModel.SelectedClips.Contains(hit.Clip.Id);
            var x0 = HeaderWidth + viewModel.Viewport.ToX(hit.Clip.Start);
            var x1 = HeaderWidth + viewModel.Viewport.ToX(hit.Clip.End);
            if (!_pressedAdditive && !_pressedWasSelected)
            {
                viewModel.SelectClip(hit.Clip.Id, additive: false);
            }
            else if (_pressedAdditive)
            {
                viewModel.SelectClip(hit.Clip.Id, additive: true);
            }

            if (!_pressedAdditive && point.X - x0 <= EdgeGrab && x1 - x0 > EdgeGrab * 3)
            {
                _drag = Drag.Trim;
                _trimEdge = TrimEdge.Start;
            }
            else if (!_pressedAdditive && x1 - point.X <= EdgeGrab && x1 - x0 > EdgeGrab * 3)
            {
                _drag = Drag.Trim;
                _trimEdge = TrimEdge.End;
            }
            else
            {
                _drag = Drag.Move;
            }

            return;
        }

        _drag = Drag.Scrub;
        _pressedClip = Guid.Empty;
        if (point.Y > RulerHeight)
        {
            viewModel.ClearSelection();
        }

        viewModel.SeekTo(viewModel.Viewport.ToTime(point.X - HeaderWidth));
    }

    /// <summary>The menu acts on the selection, so a right click first selects what is under the pointer.</summary>
    private void SelectForMenu(VideoDocumentViewModel viewModel, Point point)
    {
        if (point.X < HeaderWidth || point.Y <= RulerHeight || ClipAt(point) is not { } hit)
        {
            viewModel.ClearSelection();
        }
        else if (!viewModel.SelectedClips.Contains(hit.Clip.Id))
        {
            viewModel.SelectClip(hit.Clip.Id, additive: false);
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
        switch (_drag)
        {
            case Drag.Scrub:
                viewModel.SeekTo(viewModel.Viewport.ToTime(point.X - HeaderWidth));
                EdgeScroll(viewModel, point.X);
                break;
            case Drag.Move when Math.Abs(point.X - _pressPoint.X) + Math.Abs(point.Y - _pressPoint.Y) >= DragThreshold || _plan is not null:
                var rawDelta = viewModel.Viewport.SpanOf(point.X - _pressPoint.X);
                var target = RowAt(point.Y) is { } row && viewModel.Project.FindClip(_pressedClip) is { } from && from.Track.Kind == row.Track.Kind ? row.Track : null;
                _plan = viewModel.PlanMove(rawDelta, _pressedClip, target);
                EdgeScroll(viewModel, point.X);
                EdgeScrollRows(viewModel, point.Y);
                InvalidateVisual();
                break;
            case Drag.Trim:
                var edgeTime = viewModel.Viewport.ToTime(point.X - HeaderWidth);
                var edit = viewModel.PlanTrim(_pressedClip, _trimEdge, edgeTime);
                _plan = (edit, MediaTime.Zero);
                InvalidateVisual();
                break;
            case Drag.TransitionEdge:
                _plan = (viewModel.PlanTransitionDuration(_draggedTransition, viewModel.Viewport.ToTime(point.X - HeaderWidth)), MediaTime.Zero);
                InvalidateVisual();
                break;
            default:
                Cursor = CursorAt(point);
                break;
        }
    }

    private Cursor? CursorAt(Point point)
    {
        if (point.Y > RulerHeight && CutButtonUnder(point) is not null)
        {
            return new Cursor(StandardCursorType.Hand);
        }

        if (point.Y > RulerHeight && TransitionUnder(point) is { } block)
        {
            var edge = point.X - block.Rect.Left <= EdgeGrab || block.Rect.Right - point.X <= EdgeGrab;
            return new Cursor(edge ? StandardCursorType.SizeWestEast : StandardCursorType.Hand);
        }

        if (ViewModel is not { } viewModel || point.Y <= RulerHeight || ClipAt(point) is not { } hit)
        {
            return null;
        }

        var x0 = HeaderWidth + viewModel.Viewport.ToX(hit.Clip.Start);
        var x1 = HeaderWidth + viewModel.Viewport.ToX(hit.Clip.End);
        return point.X - x0 <= EdgeGrab || x1 - point.X <= EdgeGrab ? new Cursor(StandardCursorType.SizeWestEast) : new Cursor(StandardCursorType.Hand);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (ViewModel is { } viewModel)
        {
            if (_plan is { } plan)
            {
                viewModel.ApplyEdit(plan.Edit, _drag switch
                {
                    Drag.Trim => "Cmd_TrimClip",
                    Drag.TransitionEdge => "Cmd_Transition",
                    _ => "Cmd_MoveClips",
                });
            }
            else if (_drag == Drag.Move && _pressedWasSelected && !_pressedAdditive)
            {
                viewModel.ClearSelectionExcept(_pressedClip);
            }
        }

        _plan = null;
        _drag = Drag.None;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        if (e.GetPosition(this).X < HeaderWidth && (e.KeyModifiers & KeyModifiers.Control) == 0)
        {
            viewModel.TimelineScroll -= e.Delta.Y * WheelRows;
        }
        else if ((e.KeyModifiers & KeyModifiers.Control) != 0)
        {
            viewModel.Viewport.ZoomAt(Math.Pow(WheelZoom, e.Delta.Y), Math.Max(0, e.GetPosition(this).X - HeaderWidth));
        }
        else
        {
            var pixels = (e.Delta.X != 0 ? e.Delta.X : -e.Delta.Y) * -60;
            viewModel.Viewport.ScrollByPixels(pixels);
        }

        e.Handled = true;
    }

    private void EdgeScrollRows(VideoDocumentViewModel viewModel, double y)
    {
        if (y > Bounds.Height - 16)
        {
            viewModel.TimelineScroll += 12;
        }
        else if (y < RulerHeight + 16)
        {
            viewModel.TimelineScroll -= 12;
        }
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
