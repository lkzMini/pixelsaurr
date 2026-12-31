using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.App.Controls;

/// <summary>
/// Common behaviour of document canvases: zoom with the wheel, pan with Space+drag or the middle button,
/// and tool input forwarded in document coordinates.
/// </summary>
public abstract class ZoomPanCanvas : Control, IDocumentCanvas
{
    public static readonly StyledProperty<Viewport?> ViewportProperty =
        AvaloniaProperty.Register<ZoomPanCanvas, Viewport?>(nameof(Viewport));

    public static readonly StyledProperty<ICanvasInputHandler?> InputHandlerProperty =
        AvaloniaProperty.Register<ZoomPanCanvas, ICanvasInputHandler?>(nameof(InputHandler));

    private bool _spaceDown;
    private Point? _panFrom;
    private MouseButton _toolButton;
    private CanvasPointer _lastInput;

    protected ZoomPanCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public Viewport? Viewport
    {
        get => GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    public ICanvasInputHandler? InputHandler
    {
        get => GetValue(InputHandlerProperty);
        set => SetValue(InputHandlerProperty, value);
    }

    /// <summary>The view size or the viewport changed: place the document (fit on first show) and repaint.</summary>
    protected abstract void Placed();

    protected virtual void OnViewportChanged() => InvalidateVisual();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ViewportProperty)
        {
            if (change.GetOldValue<Viewport?>() is { } old)
            {
                old.Changed -= ViewportChanged;
            }

            if (change.GetNewValue<Viewport?>() is { } viewport)
            {
                viewport.Changed += ViewportChanged;
            }

            Placed();
        }
        else if (change.Property == BoundsProperty)
        {
            Placed();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Viewport = null;
    }

    private void ViewportChanged(object? sender, EventArgs e) => OnViewportChanged();

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Viewport is not { } viewport)
        {
            return;
        }

        var p = e.GetPosition(this);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            viewport.PanBy(e.Delta.Y * 60, 0);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            viewport.PanBy(e.Delta.X * 60, e.Delta.Y * 60);
        }
        else if (e.Delta.Y != 0)
        {
            var factor = Math.Pow(1.25, e.Delta.Y);
            viewport.ZoomAt(viewport.Zoom * factor, p.X, p.Y);
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Space && !_spaceDown)
        {
            _spaceDown = true;
            Cursor = new Cursor(StandardCursorType.Hand);
            e.Handled = true;
        }
        else
        {
            InputHandler?.KeyDown(e);
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space)
        {
            _spaceDown = false;
            Cursor = InputHandler?.Cursor;
            e.Handled = true;
        }
    }

    /// <summary>The key release goes to whatever took the focus, so panning must not wait for it.</summary>
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _spaceDown = false;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (_toolButton != MouseButton.None || _panFrom is not null)
        {
            e.Handled = true;
            return;
        }

        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsMiddleButtonPressed || (_spaceDown && point.Properties.IsLeftButtonPressed))
        {
            _panFrom = point.Position;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (Viewport is { } viewport && InputHandler is { } handler)
        {
            var (x, y) = viewport.ToImage(point.Position.X, point.Position.Y);
            e.Pointer.Capture(this);
            _toolButton = point.Properties.PointerUpdateKind.GetMouseButton();
            _lastInput = new CanvasPointer(x, y, _toolButton == MouseButton.Right, e.KeyModifiers, e.ClickCount, PressureOf(point));
            handler.PointerPressed(_lastInput);
            e.Handled = true;
        }
    }

    private static double? PressureOf(PointerPoint point) =>
        point.Pointer.Type == PointerType.Pen && point.Properties.Pressure > 0 ? point.Properties.Pressure : null;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_panFrom is { } from && Viewport is { } panned)
        {
            panned.PanBy(position.X - from.X, position.Y - from.Y);
            _panFrom = position;
            return;
        }

        if (Viewport is { } viewport && InputHandler is { } handler)
        {
            if (!_spaceDown && Cursor != handler.Cursor)
            {
                Cursor = handler.Cursor;
            }

            var (x, y) = viewport.ToImage(position.X, position.Y);
            var input = new CanvasPointer(x, y, _toolButton == MouseButton.Right, e.KeyModifiers, 0, PressureOf(e.GetCurrentPoint(this)));
            if (_toolButton != MouseButton.None)
            {
                _lastInput = input;
            }

            handler.PointerMoved(input, _toolButton != MouseButton.None);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_panFrom is not null)
        {
            _panFrom = null;
            e.Pointer.Capture(null);
            return;
        }

        if (_toolButton == MouseButton.None || e.InitialPressMouseButton != _toolButton)
        {
            return;
        }

        if (Viewport is { } viewport)
        {
            var position = e.GetPosition(this);
            var (x, y) = viewport.ToImage(position.X, position.Y);
            _lastInput = new CanvasPointer(x, y, _toolButton == MouseButton.Right, e.KeyModifiers, 0);
        }

        FinishInteraction();
        e.Pointer.Capture(null);
    }

    /// <summary>A window or a system gesture took the mouse mid-drag: finish where the pointer was last seen.</summary>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _panFrom = null;
        FinishInteraction();
    }

    private void FinishInteraction()
    {
        if (_toolButton == MouseButton.None)
        {
            return;
        }

        _toolButton = MouseButton.None;
        InputHandler?.PointerReleased(_lastInput with { ClickCount = 0 });
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        InputHandler?.PointerLeft();
    }
}
