using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Layer → Shadow and outline, seen on the image while they change.</summary>
public sealed partial class LayerEffectsViewModel : DialogViewModel<LayerEffects>
{
    private readonly AdjustmentParameterViewModel _strength;
    private readonly AdjustmentParameterViewModel _distance;
    private readonly AdjustmentParameterViewModel _direction;
    private readonly AdjustmentParameterViewModel _blur;
    private readonly AdjustmentParameterViewModel _width;

    /// <param name="imageSide">Shortest side of the image: what is seen well in a small one is not seen in a photo.</param>
    /// <param name="coversAll">The layer fills the image, so nothing can be seen around it.</param>
    public LayerEffectsViewModel(LayerEffects? current, int imageSide, bool coversAll)
    {
        CoversAll = coversAll;
        var unit = Math.Clamp(imageSide / 200.0, 2, 40);
        _strength = Slider("Effects_Strength", 0, 100, 60);
        _distance = Slider("Effects_Distance", 0, 300, Math.Round(unit));
        _direction = Slider("Effects_Direction", 0, 360, 45);
        _blur = Slider("Effects_Blur", 0, 300, Math.Round(unit * 1.5));
        _width = Slider("Effects_Width", 1, 200, Math.Round(unit));
        ShadowParameters = [_strength, _distance, _blur, _direction];
        OutlineParameters = [_width];
        HasShadow = current is null || current.Shadow is not null;
        HasOutline = current?.Outline is not null;
        if (current?.Shadow is { } shadow)
        {
            ShadowColor = FromCore(shadow.Color);
            _strength.Value = Math.Round(shadow.Opacity * 100);
            _distance.Value = Math.Round(Math.Sqrt((shadow.OffsetX * shadow.OffsetX) + (shadow.OffsetY * shadow.OffsetY)));
            _direction.Value = _distance.Value > 0 ? (Math.Round(Math.Atan2(shadow.OffsetY, shadow.OffsetX) * 180 / Math.PI) + 360) % 360 : 45;
            _blur.Value = Math.Round(shadow.Blur);
        }

        if (current?.Outline is { } outline)
        {
            OutlineColor = FromCore(outline.Color);
            _width.Value = Math.Round(outline.Width);
        }

        foreach (var parameter in ShadowParameters.Concat(OutlineParameters))
        {
            parameter.PropertyChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }

        PropertyChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<AdjustmentParameterViewModel> ShadowParameters { get; }

    public IReadOnlyList<AdjustmentParameterViewModel> OutlineParameters { get; }

    public bool CoversAll { get; }

    [ObservableProperty]
    public partial bool HasShadow { get; set; }

    [ObservableProperty]
    public partial bool HasOutline { get; set; }

    [ObservableProperty]
    public partial Color ShadowColor { get; set; } = Colors.Black;

    [ObservableProperty]
    public partial Color OutlineColor { get; set; } = Colors.White;

    [ObservableProperty]
    public partial bool Preview { get; set; } = true;

    /// <summary>Null when neither is chosen.</summary>
    public LayerEffects? Effects
    {
        get
        {
            var angle = _direction.Value * Math.PI / 180;
            var shadow = HasShadow
                ? new ShadowEffect(ToCore(ShadowColor), _strength.Value / 100, Math.Round(Math.Cos(angle) * _distance.Value, 1), Math.Round(Math.Sin(angle) * _distance.Value, 1), _blur.Value)
                : null;
            return HasShadow || HasOutline ? new LayerEffects(shadow, HasOutline ? new OutlineEffect(ToCore(OutlineColor), _width.Value) : null) : null;
        }
    }

    protected override LayerEffects BuildResult() => Effects ?? new LayerEffects(null, null);

    private static AdjustmentParameterViewModel Slider(string key, double minimum, double maximum, double normal) =>
        new(new AdjustmentParameter(key, minimum, maximum, normal), Localizer.Instance[key]);

    private static RgbaColor ToCore(Color c) => new(c.R, c.G, c.B, c.A);

    private static Color FromCore(RgbaColor c) => new(c.A, c.R, c.G, c.B);
}
