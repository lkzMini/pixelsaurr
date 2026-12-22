using Avalonia.Controls;
using Lienzo.App.Controls;

namespace Lienzo.App.Views;

public partial class RasterEditorView : UserControl
{
    private const double NarrowBelow = 900;

    public RasterEditorView()
    {
        InitializeComponent();
        PanelMemory.Attach(this, Panels, (Panels.ColumnDefinitions[3], "image.right"));
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < NarrowBelow);
    }
}
