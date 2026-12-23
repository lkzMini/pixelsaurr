using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>What a new selection does with the previous one.</summary>
public sealed record SelectionModeChoice(SelectionMode Mode)
{
    public string Icon => "Select" + Mode;

    public string Help => Services.Localizer.Instance["SelectMode_" + Mode];
}

/// <summary>Choosing the part of the image that changes.</summary>
public sealed partial class RasterDocumentViewModel
{
    private double? _pendingSoftness;
    private bool _syncingSoftness;

    public IReadOnlyList<SelectionModeChoice> SelectionModes { get; } = [.. Enum.GetValues<SelectionMode>().Select(m => new SelectionModeChoice(m))];

    [ObservableProperty]
    public partial SelectionModeChoice? SelectedSelectionMode { get; set; }

    /// <summary>Pixels that the edge of the selection takes to fade out.</summary>
    [ObservableProperty]
    public partial double SelectionSoftness { get; set; }

    /// <summary>The keys go before the choice in the options bar.</summary>
    public SelectionMode SelectionModeFor(KeyModifiers modifiers) => (modifiers & (KeyModifiers.Shift | KeyModifiers.Alt)) switch
    {
        KeyModifiers.Shift => SelectionMode.Add,
        KeyModifiers.Alt => SelectionMode.Subtract,
        KeyModifiers.Shift | KeyModifiers.Alt => SelectionMode.Intersect,
        _ => SelectedSelectionMode?.Mode ?? SelectionMode.Replace,
    };

    [RelayCommand]
    private void SelectAll() => SetSelection(Selections.All(_document.Width, _document.Height), "Doc_SelectAll");

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Deselect() => SetSelection(null, "Doc_Deselect");

    [RelayCommand]
    private Task InvertSelection()
    {
        var (current, width, height) = (_document.Selection, _document.Width, _document.Height);
        return SelectAsync("Doc_InvertSelection", IsQuick(current, current?.Softness ?? 0), () => Selections.Invert(current, width, height));
    }

    /// <summary>Selects a drawn shape. It takes ownership of <paramref name="shape"/>.</summary>
    public Task SelectShapeAsync(SKPath shape, SelectionMode mode)
    {
        var (current, softness, width, height) = (_document.Selection, SelectionSoftness, _document.Width, _document.Height);
        return SelectAsync("Doc_Select", IsQuick(mode == SelectionMode.Replace ? null : current, softness), () =>
        {
            using (shape)
            {
                return Selections.Combine(current, shape, mode, width, height, softness);
            }
        });
    }

    /// <summary>Selects what has the colour of a point, in the picture as it looks.</summary>
    public async Task SelectColorAsync(int x, int y, SelectionMode mode)
    {
        if (!CanEdit || !_document.Grid.Bounds.Contains(x, y))
        {
            return;
        }

        if (IsRemovingBackground && mode != SelectionMode.Replace)
        {
            await CorrectBackgroundAsync(x, y, mode);
            return;
        }

        var (current, softness, tolerance, contiguous) = (_document.Selection, SelectionSoftness, (int)FillTolerance, FillContiguous);
        var picture = Picture();
        await SelectAsync("Doc_Select", isQuick: false, () =>
            Selections.Combine(current, ColorSelection.Similar(picture(), x, y, tolerance, contiguous), mode, softness));
    }

    /// <summary>The picture as it looks, to be asked for in the background. A single plain layer is not copied.</summary>
    private Func<PixelBuffer> Picture()
    {
        var (states, width, height) = (SeenLayers(), _document.Width, _document.Height);
        return () => states is [{ Opacity: >= 1, Mask: null, Effects: null } and not FolderState and var only] ? only.Pixels : Compositor.Flatten(states, width, height);
    }

    private LayerState[] SeenLayers() => [.. LayerState.Of(_document.Tree).Where(s => !s.IsNothing)];

    /// <summary>Shapes with a sharp edge take a few milliseconds; the rest is done in the background.</summary>
    private static bool IsQuick(RasterSelection? current, double softness) => softness <= 0 && current is not { Sharp.IsShape: false };

    private async Task SelectAsync(string description, bool isQuick, Func<RasterSelection?> build)
    {
        if (!CanEdit)
        {
            return;
        }

        if (isQuick)
        {
            SetSelection(build(), description);
            return;
        }

        _working = true;
        RasterSelection? selection;
        try
        {
            selection = await Task.Run(build);
        }
        finally
        {
            _working = false;
        }

        SetSelection(selection, description);
        RedrawOverlay();
    }

    partial void OnSelectionSoftnessChanged(double value)
    {
        if (_syncingSoftness)
        {
            return;
        }

        if (IsRemovingBackground)
        {
            AdjustBackground();
            return;
        }

        if (_document.Selection is null)
        {
            return;
        }

        var isRunning = _pendingSoftness is not null;
        _pendingSoftness = value;
        if (!isRunning)
        {
            _ = SoftenAsync();
        }
    }

    /// <summary>Follows the softness while it is being changed, skipping the values in between.</summary>
    private async Task SoftenAsync()
    {
        while (_pendingSoftness is { } softness)
        {
            if (_document.Selection is { } current && current.Softness != softness && CanEdit)
            {
                await SelectAsync("Doc_Select", isQuick: softness <= 0, () => Selections.Soften(current, softness));
            }

            if (_pendingSoftness == softness)
            {
                _pendingSoftness = null;
            }
        }
    }

    /// <summary>Undo brings back a selection with its own softness.</summary>
    private void SyncSoftness()
    {
        if (!IsRemovingBackground && _document.Selection is { } selection && _pendingSoftness is null)
        {
            _syncingSoftness = true;
            SelectionSoftness = selection.Softness;
            _syncingSoftness = false;
        }
    }
}
