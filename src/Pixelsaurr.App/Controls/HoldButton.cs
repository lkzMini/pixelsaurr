using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Pixelsaurr.App.Controls;

/// <summary>A button that matters while it is held down, with the mouse or the space bar.</summary>
public sealed class HoldButton : Button
{
    public static readonly StyledProperty<bool> IsHeldProperty =
        AvaloniaProperty.Register<HoldButton, bool>(nameof(IsHeld), defaultBindingMode: BindingMode.TwoWay);

    public HoldButton()
    {
        AddHandler(PointerPressedEvent, (_, e) => SetCurrentValue(IsHeldProperty, e.GetCurrentPoint(this).Properties.IsLeftButtonPressed), RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => Release(), RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, _) => Release();
        LostFocus += (_, _) => Release();
    }

    public bool IsHeld
    {
        get => GetValue(IsHeldProperty);
        set => SetValue(IsHeldProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Space)
        {
            SetCurrentValue(IsHeldProperty, true);
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space)
        {
            Release();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Release();
        base.OnDetachedFromVisualTree(e);
    }

    private void Release() => SetCurrentValue(IsHeldProperty, false);
}
