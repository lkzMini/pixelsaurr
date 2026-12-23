using Avalonia.Controls;

namespace Pixelsaurr.App.Views;

/// <summary>
/// Under the canvas: what the last action did or why it could not be done, or else what to do now. One takes the place
/// of the other, so the canvas never changes size under the pointer.
/// </summary>
public partial class ScopeSelector : UserControl
{
    public ScopeSelector() => InitializeComponent();
}
