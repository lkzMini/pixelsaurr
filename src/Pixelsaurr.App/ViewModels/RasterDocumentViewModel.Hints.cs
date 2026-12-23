namespace Pixelsaurr.App.ViewModels;

public sealed partial class RasterDocumentViewModel
{
    private bool _toolChosen;

    /// <summary>One line under the canvas saying what can be done now.</summary>
    public string NextStep
    {
        get
        {
            if (SelectedTool is not { } tool)
            {
                return string.Empty;
            }

            if (!_toolChosen && _document.History.UndoCount == 0)
            {
                return Loc[_document.SourceFile is null && _document.FilePath is null ? "Next_EmptyImage" : "Next_PhotoOpen"];
            }

            if (IsRemovingBackground)
            {
                return Loc[CorrectsWithBrush ? "Next_BackgroundBrush" : HasSelection ? (MarksByColor ? "Next_BackgroundMarked" : "Next_SubjectMarked") : "Next_BackgroundEmpty"];
            }

            if (_tools[RasterToolKind.Clone] is CloneTool { HasSource: true } && tool.Kind == RasterToolKind.Clone)
            {
                return Loc["Next_CloneReady"];
            }

            if (tool.Kind == RasterToolKind.Straighten && IsTurned)
            {
                return Loc[EditsWholeImage ? "Next_Turned" : "Next_TurnedLayer"];
            }

            if (tool.Kind == RasterToolKind.Crop)
            {
                return Loc[!HasCropFrame ? "Next_CropWhole" : EditsWholeImage ? "Next_CropMarked" : "Next_CropLayerMarked"];
            }

            if (tool.Kind == RasterToolKind.Move && !HasSelection)
            {
                return tool.Help + " " + Loc["Next_MoveLayer"];
            }

            return HasSelection ? tool.Help + " " + Loc["Next_PixelSelection"] : tool.Help + " " + Loc["Next_Undo"];
        }
    }

    private void InitializeHints()
    {
        _document.History.Changed += (_, _) =>
        {
            StatusMessage = string.Empty;
            OnPropertyChanged(nameof(NextStep));
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SelectedTool))
            {
                _toolChosen = true;
                StatusMessage = string.Empty;
            }

            if (e.PropertyName is nameof(SelectedTool) or nameof(HasSelection) or nameof(HasCropFrame) or nameof(IsRemovingBackground) or nameof(MarksByColor) or nameof(CorrectsWithBrush) or nameof(IsTurned))
            {
                OnPropertyChanged(nameof(NextStep));
            }
        };
    }
}
