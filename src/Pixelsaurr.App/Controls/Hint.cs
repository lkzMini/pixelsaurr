using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Pixelsaurr.App.Controls;

/// <summary>
/// The tooltip of a control: <c>Tip</c> says what it does; while the control is disabled, <c>Why</c> is added to say why
/// and how to enable it.
/// </summary>
public static class Hint
{
    public static readonly AttachedProperty<string?> TipProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Tip", typeof(Hint));

    public static readonly AttachedProperty<string?> WhyProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Why", typeof(Hint));

    static Hint()
    {
        TipProperty.Changed.AddClassHandler<Control>((control, _) => Refresh(control));
        WhyProperty.Changed.AddClassHandler<Control>((control, _) => Refresh(control));
        InputElement.IsEffectivelyEnabledProperty.Changed.AddClassHandler<Control>((control, _) => Refresh(control));
    }

    public static string? GetTip(Control control) => control?.GetValue(TipProperty);

    public static void SetTip(Control control, string? value) => control?.SetValue(TipProperty, value);

    public static string? GetWhy(Control control) => control?.GetValue(WhyProperty);

    public static void SetWhy(Control control, string? value) => control?.SetValue(WhyProperty, value);

    internal static void Refresh(Control control)
    {
        var tip = GetTip(control);
        var why = control.IsEffectivelyEnabled ? null : GetWhy(control);
        if (tip is null && why is null)
        {
            return;
        }

        if (tip is not null && control is ValueSlider slider)
        {
            tip += "\n\n" + slider.HowTo;
        }

        ToolTip.SetShowOnDisabled(control, true);
        ToolTip.SetTip(control, why is null ? tip : tip is null ? why : tip + "\n\n" + why);
    }
}
