using Avalonia.Controls;

namespace Lienzo.App.Views;

public partial class RasterEditorView : UserControl
{
    private const double NarrowBelow = 900;

    public RasterEditorView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < NarrowBelow);
    }
}
