using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Pixelsaurr.App.Services;

namespace Pixelsaurr.App.Controls;

/// <summary>
/// The slider of the whole app: it only stops at whole steps, holds on gently to its normal value, goes back to it with
/// a double click and moves one step with the arrow keys (docs/DECISIONS.md D-048).
/// </summary>
[PseudoClasses(":pressed")]
public sealed partial class ValueSlider : Slider
{
    /// <summary>How near the normal value, in screen units, the handle goes to it. A short bar jumps several steps per pixel.</summary>
    private const double MagnetReach = 3;

    private const int StepsPerPage = 10;

    public static readonly StyledProperty<double> NormalProperty = AvaloniaProperty.Register<ValueSlider, double>(nameof(Normal));

    public static readonly StyledProperty<double> StepProperty = AvaloniaProperty.Register<ValueSlider, double>(nameof(Step), 1);

    public static readonly StyledProperty<string> UnitProperty = AvaloniaProperty.Register<ValueSlider, string>(nameof(Unit), string.Empty);

    /// <summary>A new adjustment starts: what follows is one undo step, apart from the previous one.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> AdjustingEvent =
        RoutedEvent.Register<ValueSlider, RoutedEventArgs>("Adjusting", RoutingStrategies.Bubble);

    private Track? _track;
    private double? _grab;
    private bool _keyIsDown;

    static ValueSlider()
    {
        NormalProperty.Changed.AddClassHandler<ValueSlider>((slider, _) => Hint.Refresh(slider));
        UnitProperty.Changed.AddClassHandler<ValueSlider>((slider, _) => Hint.Refresh(slider));
    }

    public ValueSlider()
    {
        // Before the track and the handle, which would move to the exact pixel.
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, _) => Release();
    }

    protected override Type StyleKeyOverride => typeof(Slider);

    /// <summary>The value that changes nothing, or the one it starts with.</summary>
    public double Normal
    {
        get => GetValue(NormalProperty);
        set => SetValue(NormalProperty, value);
    }

    public double Step
    {
        get => GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    /// <summary>What comes after the number in the tooltip.</summary>
    public string Unit
    {
        get => GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    /// <summary>How to use it, added to its tooltip.</summary>
    public string HowTo => Localizer.Instance.Format("Tip_SliderHow", Normal.ToString("0.##", Localizer.Instance.Culture) + Unit);

    /// <summary>Sets a value as one adjustment of its own, inside the limits and on a whole step.</summary>
    public void Adjust(double value)
    {
        RaiseEvent(new RoutedEventArgs(AdjustingEvent));
        SetCurrentValue(ValueProperty, Rounded(value));
    }

    /// <summary>Reads what a person types: "80", "80 %", "-3,5 dB". In a scale that is all negative, "16" means -16.</summary>
    public bool TryAdjust(string? text)
    {
        var match = TypedNumber().Match((text ?? string.Empty).Replace('−', '-'));
        if (!match.Success || !double.TryParse(match.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        Adjust(Maximum <= 0 && value > 0 ? -value : value);
        return true;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _track = e.NameScope.Find<Track>("PART_Track");
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var page = Step * StepsPerPage;
        double? value = e.KeyModifiers != KeyModifiers.None ? null : e.Key switch
        {
            Key.Left or Key.Down => Value - Step,
            Key.Right or Key.Up => Value + Step,
            Key.PageDown => Value - page,
            Key.PageUp => Value + page,
            Key.Home => Minimum,
            Key.End => Maximum,
            _ => null,
        };
        if (value is not { } next)
        {
            return;
        }

        e.Handled = true;
        if (_keyIsDown)
        {
            SetCurrentValue(ValueProperty, Rounded(next));
        }
        else
        {
            _keyIsDown = true;
            Adjust(next);
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        _keyIsDown = false;
        base.OnKeyUp(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        _keyIsDown = false;
        base.OnLostFocus(e);
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_track?.Thumb is not { } thumb || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        Focus();
        if (e.ClickCount == 2)
        {
            // Still the same adjustment as the first click, which may have moved the handle.
            SetCurrentValue(ValueProperty, Rounded(Normal));
            return;
        }

        RaiseEvent(new RoutedEventArgs(AdjustingEvent));
        e.Pointer.Capture(this);

        // It would open over the picture, and over the bar itself, in the middle of the drag.
        ToolTip.SetServiceEnabled(this, false);
        PseudoClasses.Set(":pressed", true);
        var x = e.GetPosition(_track).X;
        var onHandle = Math.Abs(x - thumb.Bounds.Center.X) <= thumb.Bounds.Width / 2;
        _grab = onHandle ? x - thumb.Bounds.Center.X : 0;
        if (!onHandle)
        {
            MoveTo(x);
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_grab is { } grab)
        {
            e.Handled = true;
            MoveTo(e.GetPosition(_track).X - grab);
        }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_grab is not null)
        {
            e.Handled = true;
            e.Pointer.Capture(null);
            Release();
        }
    }

    private void Release()
    {
        ToolTip.SetServiceEnabled(this, true);
        _grab = null;
        PseudoClasses.Set(":pressed", false);
    }

    /// <summary>Puts the middle of the handle at <paramref name="x"/> of the track.</summary>
    private void MoveTo(double x)
    {
        if (_track?.Thumb is not { } thumb || _track.Bounds.Width - thumb.Bounds.Width is var length && length <= 0 || Maximum <= Minimum)
        {
            return;
        }

        var start = thumb.Bounds.Width / 2;
        var normal = start + ((Normal - Minimum) / (Maximum - Minimum) * length);
        var value = Minimum + ((x - start) / length * (Maximum - Minimum));
        SetCurrentValue(ValueProperty, Rounded(Math.Abs(x - normal) <= MagnetReach ? Normal : value));
    }

    private double Rounded(double value)
    {
        var steps = Math.Round((Math.Clamp(value, Minimum, Maximum) - Minimum) / Step);
        return Math.Clamp(Math.Round(Minimum + (steps * Step), 6), Minimum, Maximum);
    }

    [GeneratedRegex(@"[-+]?\d+([.,]\d+)?")]
    private static partial Regex TypedNumber();
}
