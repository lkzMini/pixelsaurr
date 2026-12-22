using Avalonia.Controls;
using Avalonia.Input;

namespace Pixelsaurr.App.Views;

public partial class ShortcutsWindow : Window
{
    public ShortcutsWindow() => InitializeComponent();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Escape or Key.F1)
        {
            Close();
        }
    }
}
