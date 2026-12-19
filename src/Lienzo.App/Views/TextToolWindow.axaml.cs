using Avalonia.Controls;

namespace Lienzo.App.Views;

public partial class TextToolWindow : Window
{
    public TextToolWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Input.Focus();
    }
}
