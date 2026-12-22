using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Pixelsaurr.App.Controls;

/// <summary>The number of a <see cref="ValueSlider"/>. A click turns it into a field to type the value; Enter accepts and Esc leaves it as it was.</summary>
public sealed class ValueText : Border
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<ValueText, string?>(nameof(Text));

    public static readonly StyledProperty<TextAlignment> TextAlignmentProperty = AvaloniaProperty.Register<ValueText, TextAlignment>(nameof(TextAlignment));

    public static readonly StyledProperty<ValueSlider?> SliderProperty = AvaloniaProperty.Register<ValueText, ValueSlider?>(nameof(Slider));

    private readonly TextBlock _shown = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };

    public ValueText()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        Child = _shown;
        _shown.Bind(TextBlock.TextProperty, this.GetObservable(TextProperty));
        _shown.Bind(TextBlock.TextAlignmentProperty, this.GetObservable(TextAlignmentProperty));
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public TextAlignment TextAlignment
    {
        get => GetValue(TextAlignmentProperty);
        set => SetValue(TextAlignmentProperty, value);
    }

    public ValueSlider? Slider
    {
        get => GetValue(SliderProperty);
        set => SetValue(SliderProperty, value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Child == _shown && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            Edit();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Child == _shown && e.Key is Key.Enter or Key.F2)
        {
            e.Handled = true;
            Edit();
        }
    }

    private void Edit()
    {
        if (Slider is not { } slider)
        {
            return;
        }

        var box = new TextBox
        {
            Text = slider.Value.ToString("0.##", CultureInfo.CurrentCulture),
            FontSize = _shown.FontSize,
            TextAlignment = TextAlignment,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(1, 0),
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        box.AddHandler(KeyDownEvent, OnBoxKey, RoutingStrategies.Tunnel);
        box.LostFocus += (_, _) => Finish(box, accept: true);
        Child = box;
        box.Focus();
        box.SelectAll();
    }

    private void OnBoxKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            Finish((TextBox)sender!, accept: e.Key == Key.Enter);
            Slider?.Focus();
        }
    }

    private void Finish(TextBox box, bool accept)
    {
        if (Child != box)
        {
            return;
        }

        Child = _shown;
        if (accept)
        {
            Slider?.TryAdjust(box.Text);
        }
    }
}
