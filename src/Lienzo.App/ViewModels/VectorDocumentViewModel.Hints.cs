using Lienzo.Core.Vector;

namespace Lienzo.App.ViewModels;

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
                    return Loc["Next_Object"];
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
        _document.SceneChanged += (_, _) => OnPropertyChanged(nameof(NextStep));
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SelectedTool) or nameof(HasSelection))
            {
                OnPropertyChanged(nameof(NextStep));
            }
        };
    }
}
