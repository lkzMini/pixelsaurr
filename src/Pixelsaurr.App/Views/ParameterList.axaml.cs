using Avalonia.Controls;

namespace Pixelsaurr.App.Views;

/// <summary>A slider and a number for each of the parameters in its data context.</summary>
public partial class ParameterList : ItemsControl
{
    public ParameterList() => InitializeComponent();

    protected override Type StyleKeyOverride => typeof(ItemsControl);
}
