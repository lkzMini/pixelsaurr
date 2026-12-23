using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>What the user wants to achieve, one click away, and the comparison with how the image was.</summary>
public sealed partial class RasterDocumentViewModel
{
    /// <summary>The compared picture stays open this long, in case it is looked at again.</summary>
    private static readonly TimeSpan KeepOpen = TimeSpan.FromSeconds(5);

    private BeforePicture? _before;
    private SKImage? _openBefore;
    private IDisposable? _closingBefore;

    /// <summary>The image came with something in it, so there is a before.</summary>
    public bool HasBefore => _before is not null;

    [ObservableProperty]
    public partial bool SeesBefore { get; set; }

    /// <summary>The list of goals is unfolded.</summary>
    [ObservableProperty]
    public partial bool ShowGoals { get; set; } = true;

    [RelayCommand]
    private void StartTool(RasterToolKind kind)
    {
        SelectedTool = Tools.First(t => t.Kind == kind);
        if (kind is RasterToolKind.Spot or RasterToolKind.Clone or RasterToolKind.Hide && SelectedLayer is { } layer && IsEmpty(layer) && HasScope)
        {
            Say("Status_ChooseFull");
        }
    }

    /// <summary>What changes a picture does nothing on an empty layer: the status bar says so, and which one to use is for the user to choose.</summary>
    private RasterLayer? PictureLayer()
    {
        if (PaintableLayer() is not { } layer || !IsEmpty(layer))
        {
            return PaintableLayer();
        }

        Say(HasScope ? "Status_ChooseFull" : "Status_LayerEmpty");
        return null;
    }

    private static bool IsEmpty(RasterLayer layer) => layer.Pixels.Painted.IsEmpty || !layer.Pixels.Pixels.AsSpan().ContainsAnyExcept((byte)0);

    private void InitializeBefore()
    {
        if (_document.SourceFile is not null || _document.FilePath is not null)
        {
            _before = new BeforePicture(_document);
        }
    }

    partial void OnSeesBeforeChanged(bool value)
    {
        _closingBefore?.Dispose();
        _closingBefore = null;
        if (value)
        {
            _ = ShowBeforeAsync();
            return;
        }

        Display.Before = null;
        _closingBefore = DispatcherTimer.RunOnce(CloseBefore, KeepOpen);
    }

    private async Task ShowBeforeAsync()
    {
        if (_before is null)
        {
            return;
        }

        var picture = _openBefore ?? await _before.OpenAsync();
        if (_openBefore is not null && _openBefore != picture)
        {
            picture?.Dispose();
        }

        _openBefore ??= picture;
        if (SeesBefore)
        {
            Display.Before = _openBefore;
        }
    }

    private void CloseBefore()
    {
        _openBefore?.Dispose();
        _openBefore = null;
    }
}
