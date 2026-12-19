using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lienzo.App.Services;
using Lienzo.Imaging;

namespace Lienzo.App.ViewModels;

public sealed record ResizeRequest(int Width, int Height, ResampleMethod Method);

public sealed record CanvasSizeRequest(int Width, int Height, double AnchorX, double AnchorY, CanvasFill Fill);

public enum CanvasFill
{
    Transparent,
    White,
    Black,
}

/// <summary>Base for small modal dialogs: Accept/Cancel close the window with a result.</summary>
public abstract partial class DialogViewModel<TResult> : ObservableObject
    where TResult : class
{
    public event EventHandler<TResult?>? CloseRequested;

    protected static Localizer Loc => Localizer.Instance;

    protected abstract TResult? BuildResult();

    [RelayCommand]
    private void Accept()
    {
        if (BuildResult() is { } result)
        {
            CloseRequested?.Invoke(this, result);
        }
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, null);
}

/// <summary>Image → Resize, and the size prompt when rasterizing an SVG (without resampling method).</summary>
public sealed partial class ResizeViewModel : DialogViewModel<ResizeRequest>
{
    private readonly double _aspect;
    private bool _syncing;

    public ResizeViewModel(string title, int width, int height, bool showMethod)
    {
        Title = title;
        ShowMethod = showMethod;
        _aspect = (double)width / height;
        OriginalText = Loc.Format("Resize_Original", width, height);
        Width = width;
        Height = height;
        Methods =
        [
            new(ResampleMethod.Lanczos, Loc["Resample_Lanczos"]),
            new(ResampleMethod.Bicubic, Loc["Resample_Bicubic"]),
            new(ResampleMethod.Bilinear, Loc["Resample_Bilinear"]),
            new(ResampleMethod.Nearest, Loc["Resample_Nearest"]),
        ];
        Method = Methods[0];
    }

    public string Title { get; }

    public bool ShowMethod { get; }

    public string OriginalText { get; }

    [ObservableProperty]
    public partial decimal Width { get; set; }

    [ObservableProperty]
    public partial decimal Height { get; set; }

    [ObservableProperty]
    public partial bool KeepAspect { get; set; } = true;

    public IReadOnlyList<Choice<ResampleMethod>> Methods { get; }

    [ObservableProperty]
    public partial Choice<ResampleMethod> Method { get; set; }

    partial void OnWidthChanged(decimal value) => Sync(() => Height = Math.Max(1, Math.Round(value / (decimal)_aspect)));

    partial void OnHeightChanged(decimal value) => Sync(() => Width = Math.Max(1, Math.Round(value * (decimal)_aspect)));

    private void Sync(Action update)
    {
        if (!KeepAspect || _syncing)
        {
            return;
        }

        _syncing = true;
        update();
        _syncing = false;
    }

    protected override ResizeRequest? BuildResult()
    {
        var w = (int)Width;
        var h = (int)Height;
        return w < 1 || h < 1 || (long)w * h > ImageImporter.MaxPixels ? null : new ResizeRequest(w, h, Method.Value);
    }
}

public sealed partial class CanvasSizeViewModel : DialogViewModel<CanvasSizeRequest>
{
    public CanvasSizeViewModel(int width, int height)
    {
        OriginalText = Loc.Format("Resize_Original", width, height);
        Width = width;
        Height = height;
        Fills = [new(CanvasFill.Transparent, Loc["New_BgTransparent"]), new(CanvasFill.White, Loc["New_BgWhite"]), new(CanvasFill.Black, Loc["New_BgBlack"])];
        Fill = Fills[0];
    }

    public string OriginalText { get; }

    [ObservableProperty]
    public partial decimal Width { get; set; }

    [ObservableProperty]
    public partial decimal Height { get; set; }

    /// <summary>0–8, row by row: which part of the image stays fixed.</summary>
    [ObservableProperty]
    public partial int Anchor { get; set; } = 4;

    public IReadOnlyList<Choice<CanvasFill>> Fills { get; }

    [ObservableProperty]
    public partial Choice<CanvasFill> Fill { get; set; }

    [RelayCommand]
    private void SetAnchor(string index) => Anchor = int.Parse(index, System.Globalization.CultureInfo.InvariantCulture);

    protected override CanvasSizeRequest? BuildResult()
    {
        var w = (int)Width;
        var h = (int)Height;
        return w < 1 || h < 1 || (long)w * h > ImageImporter.MaxPixels
            ? null
            : new CanvasSizeRequest(w, h, Anchor % 3 / 2.0, Anchor / 3 / 2.0, Fill.Value);
    }
}

public sealed partial class ExportImageViewModel : DialogViewModel<ExportOptions>
{
    public ExportImageViewModel(bool hasMetadata, bool hasTransparency)
    {
        HasMetadata = hasMetadata;
        HasTransparency = hasTransparency;
        Formats = [.. Enum.GetValues<ExportFormat>().Select(f => new Choice<ExportFormat>(f, Loc["Export_Format" + f]))];
        Format = Formats[0];
    }

    public bool HasMetadata { get; }

    public bool HasTransparency { get; }

    public IReadOnlyList<Choice<ExportFormat>> Formats { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowQuality), nameof(ShowLossless), nameof(ShowMetadata), nameof(ShowAlphaWarning), nameof(ShowIconNote))]
    public partial Choice<ExportFormat> Format { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowQuality))]
    public partial bool Lossless { get; set; }

    [ObservableProperty]
    public partial decimal Quality { get; set; } = 90;

    [ObservableProperty]
    public partial bool KeepMetadata { get; set; } = true;

    public bool ShowQuality => ImageFormats.SupportsQuality(Format.Value) && !(Format.Value == ExportFormat.WebP && Lossless);

    public bool ShowLossless => Format.Value == ExportFormat.WebP;

    public bool ShowMetadata => HasMetadata && ImageFormats.SupportsMetadata(Format.Value);

    public bool ShowAlphaWarning => HasTransparency && !ImageFormats.SupportsAlpha(Format.Value);

    public bool ShowIconNote => Format.Value == ExportFormat.Ico;

    protected override ExportOptions BuildResult() => new(Format.Value, (int)Quality, Lossless, KeepMetadata && ShowMetadata);
}
