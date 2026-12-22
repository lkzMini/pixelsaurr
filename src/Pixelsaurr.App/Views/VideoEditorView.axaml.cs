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
        PanelMemory.Attach(this, TopPanels, (TopPanels.ColumnDefinitions[0], "video.library"), (TopPanels.ColumnDefinitions[4], "video.properties"));
        PanelMemory.AttachShare(this, Panels, Panels.RowDefinitions[0], Panels.RowDefinitions[2], "video.timeline");
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < NarrowBelow);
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

    /// <summary>Below this width the toolbar with every name would take two lines and hide the rows.</summary>
    private const double NarrowBelow = 1150;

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
