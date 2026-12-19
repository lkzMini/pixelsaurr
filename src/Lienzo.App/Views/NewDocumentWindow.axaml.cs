using Avalonia.Controls;

namespace Lienzo.App.Views;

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
