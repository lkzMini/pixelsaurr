using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

/// <summary>A brush of the list, with a sample of what it paints.</summary>
public sealed class BrushChoice(BrushKind kind, string label, string help)
{
    private static readonly Dictionary<BrushKind, PixelBuffer> Samples = [];
    private PixelBuffer? _sample;

    public BrushKind Kind { get; } = kind;

    public string Label { get; } = label;

    public string Help { get; } = help;

    public PixelBuffer Sample
    {
        get
        {
            if (_sample is null && !Samples.TryGetValue(Kind, out _sample))
            {
                Samples[Kind] = _sample = BrushSamples.Render(Kind, 160, 40);
            }

            return _sample;
        }
    }
}

public sealed partial class RasterDocumentViewModel
{
    public IReadOnlyList<BrushChoice> Brushes { get; private set; } = [];

    [ObservableProperty]
    public partial BrushChoice? SelectedBrush { get; set; }

    public BrushKind Brush => SelectedBrush?.Kind ?? BrushKind.HardRound;

    partial void OnSelectedBrushChanged(BrushChoice? oldValue, BrushChoice? newValue)
    {
        // The first brush keeps the settings the app starts with.
        if (oldValue is not null && newValue is not null)
        {
            var defaults = BrushDefaults.Of(newValue.Kind);
            (BrushSize, BrushHardness, BrushOpacity) = (defaults.Size, defaults.Hardness, defaults.Opacity);
        }

        OnPropertyChanged(nameof(Brush));
        OnPropertyChanged(nameof(ShowHardness));
    }
}
