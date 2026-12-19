using System.Windows.Input;

namespace Lienzo.App.ViewModels;

/// <summary>Commands that the raster and vector editors share, so menus and shortcuts reach whichever is active.</summary>
public interface ICanvasDocument
{
    ICommand ZoomInCommand { get; }

    ICommand ZoomOutCommand { get; }

    ICommand FitToScreenCommand { get; }

    ICommand ActualSizeCommand { get; }

    ICommand SelectAllCommand { get; }

    ICommand DeselectCommand { get; }

    ICommand ClearSelectionCommand { get; }

    ICommand ExportCommand { get; }

    /// <summary>Ctrl+J: duplicates the layer (raster) or the selected objects (vector).</summary>
    ICommand DuplicateCommand { get; }
}
