using Avalonia.Controls;

namespace Pixelsaurr.App.Views;

public partial class TextToolWindow : Window
{
    public TextToolWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Input.Focus();
    }
}
