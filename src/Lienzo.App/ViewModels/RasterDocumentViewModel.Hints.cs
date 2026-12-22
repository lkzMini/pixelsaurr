namespace Lienzo.App.ViewModels;

public sealed partial class RasterDocumentViewModel
{
    /// <summary>One line under the canvas saying what can be done now.</summary>
    public string NextStep
    {
        get
        {
            if (SelectedTool is not { } tool)
            {
                return string.Empty;
            }

            if (tool.Kind == RasterToolKind.Crop && HasCropFrame)
            {
                return Loc["Next_Crop"];
            }

            return HasSelection ? tool.Help + " " + Loc["Next_PixelSelection"] : tool.Help + " " + Loc["Next_Undo"];
        }
    }

    private void InitializeHints() => PropertyChanged += (_, e) =>
    {
        if (e.PropertyName is nameof(SelectedTool) or nameof(HasSelection) or nameof(HasCropFrame))
        {
            OnPropertyChanged(nameof(NextStep));
        }
    };
}
