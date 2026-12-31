using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Views;

public partial class VideoEditorView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };

    public VideoEditorView()
    {
        InitializeComponent();
        PanelMemory.Attach(this, Columns, (Columns.ColumnDefinitions[0], "video.library"));
        PanelMemory.Attach(this, TopPanels, (TopPanels.ColumnDefinitions[2], "video.properties"));
        PanelMemory.AttachShare(this, Panels, Panels.RowDefinitions[0], Panels.RowDefinitions[2], "video.tracks");
        LeftColumn.SizeChanged += (_, _) => LimitTools();
        BringIntoViewWhenShown(RecordingPanel);
        BringIntoViewWhenShown(SilencePanel);
        _timer.Tick += (_, _) => (DataContext as VideoDocumentViewModel)?.Tick();
        LibraryList.DoubleTapped += OnLibraryDoubleTapped;
        TrackHeaderArea.PointerWheelChanged += OnTrackHeaderWheel;
        Timeline.ContextMenu!.Opening += (_, e) => e.Cancel = DataContext is not VideoDocumentViewModel { HasSelection: true };
        foreach (var button in TransitionButtons.Children.OfType<Button>())
        {
            // Tunnel: the button handles the press itself and would hide it from a plain handler.
            button.AddHandler(PointerPressedEvent, OnTransitionPressed, RoutingStrategies.Tunnel);
            button.AddHandler(PointerMovedEvent, OnTransitionMoved, RoutingStrategies.Tunnel);
            button.AddHandler(PointerReleasedEvent, OnTransitionReleased, RoutingStrategies.Tunnel);
        }
    }

    private Point _transitionPress;
    private bool _draggingTransition;

    private void OnTransitionPressed(object? sender, PointerPressedEventArgs e)
    {
        _transitionPress = e.GetPosition(this);
        _draggingTransition = false;
    }

    private void OnTransitionMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Button { Tag: TransitionKind kind } button || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var moved = e.GetPosition(this) - _transitionPress;
        if (_draggingTransition || Math.Abs(moved.X) + Math.Abs(moved.Y) > 6)
        {
            _draggingTransition = true;
            button.Cursor = new Cursor(Timeline.PreviewDrop(kind, e.GetPosition(Timeline)) ? StandardCursorType.DragCopy : StandardCursorType.DragMove);
        }
    }

    private void OnTransitionReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_draggingTransition || sender is not Button button)
        {
            return;
        }

        _draggingTransition = false;
        button.Cursor = null;
        Timeline.Drop(e.GetPosition(Timeline));
        // Released outside the button, so it does not also click.
    }

    /// <summary>The tools take what they need and scroll when the library would be left without room.</summary>
    private void LimitTools() => ToolsScroll.MaxHeight = Math.Max(0, LeftColumn.Bounds.Height - LeftColumn.RowDefinitions[0].MinHeight - ExportHeight);

    private const double ExportHeight = 46;

    /// <summary>A panel that opens under its button may be below what the tool column shows.</summary>
    private static void BringIntoViewWhenShown(Control panel) => panel.PropertyChanged += (_, e) =>
    {
        if (e.Property == IsVisibleProperty && panel.IsVisible)
        {
            Dispatcher.UIThread.Post(panel.BringIntoView, DispatcherPriority.Background);
        }
    };

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    private void OnTrackHeaderWheel(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is VideoDocumentViewModel viewModel)
        {
            viewModel.TimelineScroll -= e.Delta.Y * TimelineCanvas.WheelRows;
            e.Handled = true;
        }
    }

    private void OnLibraryDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is VideoDocumentViewModel viewModel && LibraryList.SelectedItem is MediaItemViewModel item)
        {
            viewModel.AddToTimelineCommand.Execute(item);
        }
    }
}
