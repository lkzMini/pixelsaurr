using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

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

    /// <param name="isLayer">Layers keep their original, so there is only the choice of smooth or with hard edges.</param>
    public ResizeViewModel(string title, int width, int height, bool showMethod = true, bool isLayer = false)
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
        if (isLayer)
        {
            Methods = [Methods[1], Methods[3]];
        }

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
    [NotifyPropertyChangedFor(nameof(ShowQuality), nameof(ShowLossless), nameof(ShowMetadata), nameof(ShowAlphaWarning), nameof(ShowIconNote), nameof(FormatHelp))]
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

    /// <summary>What the chosen format is good for.</summary>
    public string FormatHelp => Loc["ExportHelp_" + Format.Value];

    public bool ShowIconNote => Format.Value == ExportFormat.Ico;

    protected override ExportOptions BuildResult() => new(Format.Value, (int)Quality, Lossless, KeepMetadata && ShowMetadata);
}

/// <summary>One slider of an adjustment dialog.</summary>
public sealed partial class AdjustmentParameterViewModel(AdjustmentParameter parameter, string label) : ObservableObject
{
    public AdjustmentParameter Parameter { get; } = parameter;

    public string Label { get; } = label;

    public double Minimum => Parameter.Minimum;

    public double Maximum => Parameter.Maximum;

    public double Step => Parameter.Step;

    public double Normal => Parameter.Default;

    public string Format => Parameter.Step < 1 ? "0.00" : "0";

    [ObservableProperty]
    public partial double Value { get; set; } = parameter.Default;
}

/// <summary>Image → Adjustments: sliders with live preview. The result is the parameter values.</summary>
public sealed partial class AdjustmentViewModel : DialogViewModel<double[]>
{
    public AdjustmentViewModel(AdjustmentKind kind)
    {
        Kind = kind;
        Title = Loc["Adjust_" + kind].TrimEnd('…');
        Parameters = [.. Adjustments.Parameters(kind).Select(p => new AdjustmentParameterViewModel(p, Loc[p.Key]))];
        foreach (var parameter in Parameters)
        {
            parameter.PropertyChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>A slider moved or the preview was toggled.</summary>
    public event EventHandler? Changed;

    public AdjustmentKind Kind { get; }

    public string Title { get; }

    public string Intro => Loc[Kind is AdjustmentKind.Improve or AdjustmentKind.Temperature or AdjustmentKind.ShadowsHighlights or AdjustmentKind.Vignette
        or AdjustmentKind.BlurBackground or AdjustmentKind.BrightenSubject ? "Intro_" + Kind : "Intro_Adjust"];

    public IReadOnlyList<AdjustmentParameterViewModel> Parameters { get; }

    public double[] Values => [.. Parameters.Select(p => p.Value)];

    [ObservableProperty]
    public partial bool Preview { get; set; } = true;

    partial void OnPreviewChanged(bool value) => Changed?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Reset()
    {
        foreach (var parameter in Parameters)
        {
            parameter.Value = parameter.Parameter.Default;
        }
    }

    protected override double[] BuildResult() => Values;
}

public sealed record TextRequest(string Text, string FontFamily, double Size, bool Bold, bool Italic, Avalonia.Media.Color Color);

/// <summary>Text tool prompt: content, font, size, style and color.</summary>
public sealed partial class TextToolViewModel : DialogViewModel<TextRequest>
{
    public TextToolViewModel(IReadOnlyList<string> fonts, string fontFamily, double size, Avalonia.Media.Color color)
    {
        Fonts = fonts;
        FontFamily = fonts.Contains(fontFamily) ? fontFamily : fonts.Count > 0 ? fonts[0] : fontFamily;
        Size = size;
        Color = color;
    }

    public IReadOnlyList<string> Fonts { get; }

    /// <summary>Format of the size field: pixels in the image editor, points in an illustration.</summary>
    public string SizeFormat { get; init; } = "0 'px'";

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FontFamily { get; set; }

    [ObservableProperty]
    public partial double Size { get; set; }

    [ObservableProperty]
    public partial bool Bold { get; set; }

    [ObservableProperty]
    public partial bool Italic { get; set; }

    [ObservableProperty]
    public partial Avalonia.Media.Color Color { get; set; }

    protected override TextRequest? BuildResult() =>
        string.IsNullOrWhiteSpace(Text) ? null : new TextRequest(Text.Replace("\r\n", "\n", StringComparison.Ordinal), FontFamily, Math.Clamp(Size, 1, 2000), Bold, Italic, Color);
}

public sealed record VectorExportRequest(Vector.VectorExportFormat Format, Vector.VectorExportOptions Options, bool SelectionOnly);

/// <summary>Illustration → Export: SVG, PDF or PNG (@1x, @2x or a free scale), whole artboard or only the selection.</summary>
public sealed partial class VectorExportViewModel : DialogViewModel<VectorExportRequest>
{
    private readonly Core.Documents.Artboard _artboard;
    private readonly Core.Vector.Rect2? _selectionBounds;

    public VectorExportViewModel(bool hasSelection, Core.Documents.Artboard artboard, Core.Vector.Rect2? selectionBounds)
    {
        HasSelection = hasSelection;
        _artboard = artboard;
        _selectionBounds = selectionBounds;
        Formats = [.. Enum.GetValues<Vector.VectorExportFormat>().Select(f => new Choice<Vector.VectorExportFormat>(f, Loc["VecExportFormat_" + f]))];
        Format = Formats.First(f => f.Value == Vector.VectorExportFormat.Png);
        Scales = [new(1, Loc["VecExport_Scale1"]), new(2, Loc["VecExport_Scale2"]), new(0, Loc["VecExport_CustomScale"])];
        Scale = Scales[0];
    }

    public bool HasSelection { get; }

    public IReadOnlyList<Choice<Vector.VectorExportFormat>> Formats { get; }

    public IReadOnlyList<Choice<double>> Scales { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPng), nameof(ShowTextAsPaths), nameof(PixelSizeText), nameof(FormatHelp))]
    public partial Choice<Vector.VectorExportFormat> Format { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomScale), nameof(PixelSizeText))]
    public partial Choice<double> Scale { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PixelSizeText))]
    public partial double CustomScale { get; set; } = 3;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PixelSizeText))]
    public partial bool SelectionOnly { get; set; }

    [ObservableProperty]
    public partial bool TextAsPaths { get; set; }

    [ObservableProperty]
    public partial bool TransparentBackground { get; set; }

    /// <summary>What the chosen format is good for.</summary>
    public string FormatHelp => Loc["ExportHelp_" + Format.Value];

    public bool IsPng => Format.Value == Vector.VectorExportFormat.Png;

    public bool ShowTextAsPaths => !IsPng;

    public bool IsCustomScale => Scale.Value == 0;

    public double EffectiveScale => IsCustomScale ? Math.Clamp(CustomScale, 0.01, 64) : Scale.Value;

    /// <summary>Resulting PNG size in pixels (only meaningful for PNG).</summary>
    public string PixelSizeText
    {
        get
        {
            var bounds = SelectionOnly && _selectionBounds is { } b ? b : new Core.Vector.Rect2(0, 0, _artboard.Width, _artboard.Height);
            var w = Math.Max(1, (int)Math.Ceiling(bounds.Width * EffectiveScale));
            var h = Math.Max(1, (int)Math.Ceiling(bounds.Height * EffectiveScale));
            return Loc.Format("VecExport_PixelSize", w, h);
        }
    }

    protected override VectorExportRequest BuildResult() =>
        new(Format.Value, new Vector.VectorExportOptions(TextAsPaths: TextAsPaths && !IsPng, Scale: EffectiveScale, TransparentBackground: TransparentBackground && IsPng), SelectionOnly && HasSelection);
}
