using System.Windows.Input;

namespace Pixelsaurr.App.ViewModels;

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

    ICommand AddPictureCommand { get; }

    ICommand CutCommand { get; }

    ICommand CopyCommand { get; }

    ICommand PasteCommand { get; }

    string ZoomText { get; }

    /// <summary>What can be done now.</summary>
    string NextStep { get; }

    /// <summary>What the last action did, or why it could not be done.</summary>
    string StatusMessage { get; set; }

    /// <summary>Adds a picture file to the open document.</summary>
    Task AddFileAsync(string path);

    /// <summary>Ctrl+J: duplicates the layer (raster) or the selected objects (vector).</summary>
    ICommand DuplicateCommand { get; }

    ICommand GroupCommand { get; }

    ICommand UngroupCommand { get; }
}
