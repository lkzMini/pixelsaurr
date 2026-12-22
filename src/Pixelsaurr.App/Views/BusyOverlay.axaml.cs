using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace Pixelsaurr.App.Views;

/// <summary>Dims its area and shows a long-running operation with a Cancel button.</summary>
public partial class BusyOverlay : UserControl
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<BusyOverlay, string?>(nameof(Text));

    public static readonly StyledProperty<ICommand?> CancelCommandProperty = AvaloniaProperty.Register<BusyOverlay, ICommand?>(nameof(CancelCommand));

    public BusyOverlay() => InitializeComponent();

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ICommand? CancelCommand
    {
        get => GetValue(CancelCommandProperty);
        set => SetValue(CancelCommandProperty, value);
    }
}
