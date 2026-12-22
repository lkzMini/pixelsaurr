using Avalonia.Controls;
using Avalonia.Input;

namespace Pixelsaurr.App.Views;

/// <summary>Closing with Esc or the window's X decides nothing: the autosaves are kept for the next start.</summary>
public partial class RecoveryWindow : Window
{
    public RecoveryWindow() => InitializeComponent();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }
}
