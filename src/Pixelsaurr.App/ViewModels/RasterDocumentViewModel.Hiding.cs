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

    public bool HasHidden => SelectedItem?.HasMask == true;

    private bool CanEraseHidden => SelectedLayer?.HasMask == true;

    /// <summary>See the whole layer for a moment, also what is hidden.</summary>
    public bool SeesHidden
    {
        get => SelectedItem is { HasMask: true, IsMaskOn: false };
        set
        {
            if (CanEdit && SelectedItem is { HasMask: true } layer && layer.IsMaskOn == value)
            {
                Execute(SwitchMask(layer, !value));
            }
        }
    }

    [RelayCommand(CanExecute = nameof(HasHidden))]
    private void BringBackHidden()
    {
        if (CanEdit && ChangeableItem() is { Mask: not null } item)
        {
            IUndoableCommand[] outside = item is RasterLayer layer ? [new SetOutsideCommand(layer, layer.Outside, [.. layer.Outside.Select(p => p with { Mask = null })], "Doc_BringBack")] : [];
            Execute(new CompositeCommand("Doc_BringBack", [new SetMaskCommand(item, null, "Doc_BringBack"), .. outside, SwitchMask(item, true)]));
        }
    }

    [RelayCommand(CanExecute = nameof(CanEraseHidden))]
    private async Task EraseHidden()
    {
        if (!CanEdit || PaintableLayer() is not { Mask: not null } layer)
        {
            return;
        }

        var (width, height) = (_document.Width, _document.Height);
        if (await RunBusyAsync(Loc["Busy_Working"], _ => LayerPieces.Bake(layer, [.. LayerPieces.Plain(layer)], width, height)) is { } baked)
        {
            Rearrange(_document.Tree.Replace(layer, baked), "Doc_EraseHidden");
        }
    }

    /// <summary>Gives a layer or folder a mask to work on, being seen. Returns what it had to do, already done.</summary>
    public List<IUndoableCommand> PrepareMask(RasterItem layer, string description)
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

    private static SetPropertyCommand<bool> SwitchMask(RasterItem layer, bool isOn) =>
        new(layer, nameof(RasterItem.IsMaskOn), v => layer.IsMaskOn = v, layer.IsMaskOn, isOn, isOn ? "Doc_HideAgain" : "Doc_SeeHidden");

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
