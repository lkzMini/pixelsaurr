using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace Pixelsaurr.App.Views;

/// <summary>Dims its area and shows a long-running operation with a Cancel button.</summary>
public partial class BusyOverlay : UserControl
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<BusyOverlay, string?>(nameof(Text));

    public static readonly StyledProperty<ICommand?> CancelCommandProperty = AvaloniaProperty.Register<BusyOverlay, ICommand?>(nameof(CancelCommand));

    /// <summary>0–1; null when it is not known.</summary>
    public static readonly StyledProperty<double?> ProgressProperty = AvaloniaProperty.Register<BusyOverlay, double?>(nameof(Progress));

    public BusyOverlay() => InitializeComponent();

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double? Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public ICommand? CancelCommand
    {
        get => GetValue(CancelCommandProperty);
        set => SetValue(CancelCommandProperty, value);
    }
}
