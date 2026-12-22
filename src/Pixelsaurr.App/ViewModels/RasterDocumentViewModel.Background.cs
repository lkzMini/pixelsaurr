using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Removing the background: the app marks what looks like it, the user corrects it with the wand and removes it.</summary>
public sealed partial class RasterDocumentViewModel
{
    [ObservableProperty]
    public partial bool IsRemovingBackground { get; set; }

    /// <summary>Pixels taken from the edge of what stays, where the colour of the background is mixed in.</summary>
    [ObservableProperty]
    public partial double BackgroundTrim { get; set; } = 1;

    [RelayCommand]
    private async Task StartRemoveBackground()
    {
        LeaveEmptyLayer();
        if (!CanEdit || PaintableLayer() is null)
        {
            return;
        }

        FinishGesture();
        SelectedTool = Tools.First(t => t.Kind == RasterToolKind.Wand);
        SelectedSelectionMode = SelectionModes.First(m => m.Mode == SelectionMode.Add);
        IsRemovingBackground = true;
        var (tolerance, picture) = ((int)FillTolerance, Picture());
        await SelectAsync("Doc_MarkBackground", isQuick: false, () => ColorSelection.Background(picture(), tolerance));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task RemoveSelected()
    {
        var trim = IsRemovingBackground ? (int)BackgroundTrim : 0;
        return RemoveAsync(selection => Selections.Grow(selection, trim), IsRemovingBackground ? "Doc_RemoveBackground" : "Doc_RemoveSelected");
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task KeepSelected() => RemoveAsync(selection => Selections.Invert(selection, selection.Width, selection.Height), "Doc_KeepSelected");

    private async Task RemoveAsync(Func<RasterSelection, RasterSelection?> part, string description)
    {
        if (!CanEdit || _document.Selection is not { } selection || PaintableLayer() is not { } layer)
        {
            return;
        }

        _working = true;
        try
        {
            var mask = layer.Mask;
            if (await Task.Run(() => part(selection) is { } removed ? LayerMask.Hiding(mask, removed) : null) is { } hidden)
            {
                var steps = PrepareMask(layer, description);
                List<IUndoableCommand> rest = [new SetMaskCommand(layer, hidden, description), new SetSelectionCommand(_document, null, description)];
                rest.ForEach(s => s.Execute());
                Record(new CompositeCommand(description, [.. steps, .. rest]));
            }
        }
        finally
        {
            _working = false;
        }

        IsRemovingBackground = false;
        SelectedSelectionMode = SelectionModes[0];
        Say("Status_PartRemoved");
    }
}
