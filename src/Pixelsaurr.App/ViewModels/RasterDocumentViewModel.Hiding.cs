using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Layer masks, shown to the user as hiding without erasing.</summary>
public sealed partial class RasterDocumentViewModel
{
    public IReadOnlyList<Choice<bool>> HideModes { get; } = [new(true, Localizer.Instance["Hide_Hide"]), new(false, Localizer.Instance["Hide_BringBack"])];

    [ObservableProperty]
    public partial Choice<bool>? SelectedHideMode { get; set; }

    public bool ShowHideOptions => ActiveTool == RasterToolKind.Hide;

    public bool HasHidden => SelectedLayer?.HasMask == true;

    /// <summary>See the whole layer for a moment, also what is hidden.</summary>
    public bool SeesHidden
    {
        get => SelectedLayer is { HasMask: true, IsMaskOn: false };
        set
        {
            if (CanEdit && SelectedLayer is { HasMask: true } layer && layer.IsMaskOn == value)
            {
                Execute(SwitchMask(layer, !value));
            }
        }
    }

    [RelayCommand]
    private void StartHiding() => SelectedTool = Tools.First(t => t.Kind == RasterToolKind.Hide);

    [RelayCommand(CanExecute = nameof(HasHidden))]
    private void BringBackHidden()
    {
        if (CanEdit && PaintableLayer() is { Mask: not null } layer)
        {
            var outside = layer.Outside.Select(p => p with { Mask = null }).ToList();
            Execute(new CompositeCommand("Doc_BringBack",
                [new SetMaskCommand(layer, null, "Doc_BringBack"), new SetOutsideCommand(layer, layer.Outside, outside, "Doc_BringBack"), SwitchMask(layer, true)]));
        }
    }

    [RelayCommand(CanExecute = nameof(HasHidden))]
    private async Task EraseHidden()
    {
        if (!CanEdit || PaintableLayer() is not { Mask: not null } layer)
        {
            return;
        }

        var (width, height) = (_document.Width, _document.Height);
        if (await RunBusyAsync(Loc["Busy_Working"], _ => LayerPieces.Bake(layer, [.. LayerPieces.Plain(layer)], width, height)) is { } baked)
        {
            Execute(new ReplaceLayersCommand(_document, [.. Layers.Select(l => l == layer ? baked : l)], width, height, "Doc_EraseHidden") { SelectionAfter = _document.Selection });
            SelectedLayer = baked;
        }
    }

    /// <summary>Gives the layer a mask to work on, being seen. Returns what it had to do, already done.</summary>
    public List<IUndoableCommand> PrepareMask(RasterLayer layer, string description)
    {
        var steps = new List<IUndoableCommand>();
        if (layer.Mask is null)
        {
            steps.Add(new SetMaskCommand(layer, LayerMask.Filled(_document.Width, _document.Height, 255), description));
        }

        if (!layer.IsMaskOn)
        {
            steps.Add(SwitchMask(layer, true));
        }

        steps.ForEach(s => s.Execute());
        return steps;
    }

    private static SetPropertyCommand<bool> SwitchMask(RasterLayer layer, bool isOn) =>
        new(layer, nameof(RasterLayer.IsMaskOn), v => layer.IsMaskOn = v, layer.IsMaskOn, isOn, isOn ? "Doc_HideAgain" : "Doc_SeeHidden");

    [RelayCommand(CanExecute = nameof(HasSelectedLayer))]
    private async Task EditEffects()
    {
        if (!CanEdit || PaintableLayer() is not { } layer)
        {
            return;
        }

        var before = layer.Effects;
        var dialog = new LayerEffectsViewModel(before, Math.Min(_document.Width, _document.Height), (layer.Mask is null || !layer.IsMaskOn) && IsOpaque(layer.Pixels));
        dialog.Changed += (_, _) => layer.Effects = dialog.Preview ? dialog.Effects : before;
        layer.Effects = dialog.Effects;
        var chosen = await Dialogs.ShowDialogAsync(dialog);
        layer.Effects = before;
        var after = chosen is { Shadow: null, Outline: null } ? null : chosen;
        if (chosen is not null && after != before)
        {
            _document.History.EndMerge();
            Execute(new SetPropertyCommand<LayerEffects?>(layer, nameof(RasterLayer.Effects), v => layer.Effects = v, before, after, "Doc_Effects"));
        }
    }

    private void SyncHidden()
    {
        OnPropertyChanged(nameof(HasHidden));
        OnPropertyChanged(nameof(SeesHidden));
        BringBackHiddenCommand.NotifyCanExecuteChanged();
        EraseHiddenCommand.NotifyCanExecuteChanged();
    }
}
