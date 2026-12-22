using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.App.ViewModels;

public sealed partial class VectorDocumentViewModel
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

            if (ActiveTool == VectorToolKind.Select)
            {
                if (HasSelection)
                {
                    return Loc[Selection.Count switch
                    {
                        > 1 => "Next_Objects",
                        _ when Selection[0] is VectorShape { Geometry: TextGeometry } => "Next_TextObject",
                        _ when Selection[0] is VectorGroup => "Next_Group",
                        _ => "Next_Object",
                    }];
                }

                if (_document.Layers.OfType<VectorGroup>().All(l => l.Children.Count == 0))
                {
                    return Loc["Next_EmptyPage"];
                }
            }

            return tool.Help;
        }
    }

    private void InitializeHints()
    {
        _document.History.Changed += (_, _) => StatusMessage = string.Empty;
        SelectionChanged += (_, _) => OnPropertyChanged(nameof(NextStep));
        _document.SceneChanged += (_, _) => OnPropertyChanged(nameof(NextStep));
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SelectedTool))
            {
                StatusMessage = string.Empty;
                OnPropertyChanged(nameof(NextStep));
            }
        };
    }
}
