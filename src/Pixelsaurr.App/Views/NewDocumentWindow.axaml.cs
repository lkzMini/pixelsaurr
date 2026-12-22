using Avalonia.Controls;

namespace Pixelsaurr.App.Views;

public partial class NewDocumentWindow : Window
{
    public NewDocumentWindow()
    {
        InitializeComponent();
        Opened += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }
}
