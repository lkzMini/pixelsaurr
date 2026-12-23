using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Files;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

public sealed partial class RasterDocumentViewModel : DocumentViewModel, ICanvasDocument
{
    private readonly RasterDocument _document;

    public RasterDocumentViewModel(RasterDocument document, string embeddedMediaDirectory, IDialogService dialogs)
        : base(document, embeddedMediaDirectory, dialogs)
    {
        _document = document;
        Display = new RasterDisplay(document);
        BlendModes = [.. Enum.GetValues<BlendMode>().Select(m => new Choice<BlendMode>(m, Loc["Blend_" + m]))];
        document.Arranged += (_, _) => OnArranged();
        Viewport.Changed += (_, _) => OnPropertyChanged(nameof(ZoomText));
        ArrangeRows();
        Select(document.Layers is [.., var top] ? [top] : []);
        ScheduleThumbnails(null);
        InitializeTools();
        InitializeHints();
        InitializeBefore();
    }

    public RasterDocument Raster => _document;

    public RasterDisplay Display { get; }

    public Viewport Viewport { get; } = new();

    public IReadOnlyList<RasterLayer> Layers => _document.Layers;

    public IReadOnlyList<Choice<BlendMode>> BlendModes { get; }

    public override string KindLabel => Loc["Doc_KindRaster"];

    public override string Summary => Loc.Format("Doc_SizePx", _document.Width, _document.Height);

    public string ZoomText => $"{Viewport.Zoom * 100:0.#} %";

    [ObservableProperty]
    public partial string CursorText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowRulers { get; set; } = true;

    public override void Close()
    {
        foreach (var tool in _tools.Values.OfType<IDisposable>())
        {
            tool.Dispose();
        }

        _thumbnailTimer?.Dispose();
        Display.Dispose();
    }

    /// <summary>False while an operation works on the layers in the background: an edit made now would be lost when it ends.</summary>
    private bool CanEdit => !IsBusy && !_working;

    public override void FinishGesture() => Tool.Finish();

    public override void Undo() => StepHistory(_document.History.Undo, _document.History.UndoDescription);

    public override void Redo() => StepHistory(_document.History.Redo, _document.History.RedoDescription);

    private void StepHistory(Action step, string? description)
    {
        if (CanEdit)
        {
            Tool.Interrupt();
            _keepsSeparation = description?.StartsWith("Adjust_", StringComparison.Ordinal) == true;
            step();
            _keepsSeparation = false;
            if (description == "Doc_MarkBackground")
            {
                _corrected = null;
            }
        }
    }

    /// <summary>Tells the user something in the status bar.</summary>
    public void Say(string key) => StatusMessage = Loc[key];

    /// <summary>
    /// Applies the same change to every layer as one undo step. The selected area goes along with it
    /// or, without <paramref name="keepsSelection"/>, nothing stays selected.
    /// </summary>
    /// <param name="place">Where each point goes.</param>
    /// <param name="trims">What ends up beyond the canvas is lost.</param>
    private async Task TransformAllAsync(string description, Func<RasterLayer, int, CancellationToken, RasterLayer> transform, SKMatrix place, bool keepsSelection = true, bool trims = false)
    {
        if (!CanEdit || !await CanChangeWholeAsync())
        {
            return;
        }

        var (width, height) = (_document.Width, _document.Height);
        var items = _document.Tree.All().Select(n => n.Item).ToList();
        var layers = Layers.ToList();
        var change = LayerTransform.FromSkia(place);
        var result = await RunBusyAsync(Loc["Busy_Working"], token => items.ToDictionary(i => i, item =>
        {
            token.ThrowIfCancellationRequested();
            var result = item switch
            {
                RasterLayer layer => transform(layer, layers.IndexOf(layer), token),
                RasterFolder { Mask: { } mask } folder => folder.WithMask(transform(new RasterLayer(string.Empty, PixelBuffer.Empty(width, height)) { Mask = mask }, -1, token).Mask),
                _ => item,
            };
            if (result is RasterLayer { Pixels: var pixels } && trims)
            {
                LayerTransform.FollowTrimmed(item, result, change, pixels.Width, pixels.Height);
            }
            else if (result != item)
            {
                LayerTransform.Follow(item, result, change);
            }

            return result;
        }));
        if (result is null || result.Values.OfType<RasterLayer>().FirstOrDefault() is not { } first)
        {
            return;
        }

        (width, height) = (first.Pixels.Width, first.Pixels.Height);
        Execute(new ReplaceLayersCommand(_document, _document.Tree.Replace(i => result[i]), width, height, description)
        {
            SelectionAfter = keepsSelection ? Selections.Transform(_document.Selection, place, width, height) : null,
        });
        FitToScreen();
    }

    private Task TurnAsync(string description, Func<PixelBuffer, PixelBuffer> turn, SKMatrix matrix) =>
        TransformAllAsync(description, (layer, _, _) => LayerPieces.Transform(layer, turn, matrix), matrix);

    [RelayCommand]
    private Task RotateClockwise() => !EditsWholeImage ? TurnItemsAsync("Doc_RotateLayer", 1) : TurnAsync("Doc_Rotate", b => RasterTransforms.Rotate(b, RotateAngle.Clockwise90),
        new SKMatrix(0, -1, _document.Height, 1, 0, 0, 0, 0, 1));

    [RelayCommand]
    private Task RotateCounterClockwise() => !EditsWholeImage ? TurnItemsAsync("Doc_RotateLayer", -1) : TurnAsync("Doc_Rotate", b => RasterTransforms.Rotate(b, RotateAngle.CounterClockwise90),
        new SKMatrix(0, 1, 0, -1, 0, _document.Width, 0, 0, 1));

    [RelayCommand]
    private Task Rotate180() => !EditsWholeImage ? TurnItemsAsync("Doc_RotateLayer", 2) : TurnAsync("Doc_Rotate", b => RasterTransforms.Rotate(b, RotateAngle.Half),
        new SKMatrix(-1, 0, _document.Width, 0, -1, _document.Height, 0, 0, 1));

    [RelayCommand]
    private Task FlipHorizontal() => !EditsWholeImage ? TurnItemsAsync("Doc_FlipLayer", 0, flipsX: true) : TurnAsync("Doc_Flip", RasterTransforms.FlipHorizontal,
        new SKMatrix(-1, 0, _document.Width, 0, 1, 0, 0, 0, 1));

    [RelayCommand]
    private Task FlipVertical() => !EditsWholeImage ? TurnItemsAsync("Doc_FlipLayer", 0, flipsY: true) : TurnAsync("Doc_Flip", RasterTransforms.FlipVertical,
        new SKMatrix(1, 0, 0, 0, -1, _document.Height, 0, 0, 1));

    /// <summary>The button of the bar: of what is being edited.</summary>
    [RelayCommand]
    private Task Resize() => EditsWholeImage ? ResizeImage() : ResizeLayer();

    [RelayCommand]
    private async Task ResizeImage()
    {
        var request = await Dialogs.ShowDialogAsync(new ResizeViewModel(Loc["Resize_Title"], _document.Width, _document.Height));
        if (request is null || (request.Width == _document.Width && request.Height == _document.Height))
        {
            return;
        }

        await TransformAllAsync("Doc_Resize", (layer, _, token) => LayerPieces.Resize(layer, request.Width, request.Height, request.Method, token),
            SKMatrix.CreateScale((float)request.Width / _document.Width, (float)request.Height / _document.Height));
    }

    [RelayCommand]
    private async Task CanvasSize()
    {
        var request = await Dialogs.ShowDialogAsync(new CanvasSizeViewModel(_document.Width, _document.Height));
        if (request is null || (request.Width == _document.Width && request.Height == _document.Height))
        {
            return;
        }

        var offsetX = (int)Math.Round((request.Width - _document.Width) * request.AnchorX);
        var offsetY = (int)Math.Round((request.Height - _document.Height) * request.AnchorY);
        uint? fill = request.Fill switch
        {
            CanvasFill.White => 0xFFFFFFFF,
            CanvasFill.Black => 0xFF000000,
            _ => null,
        };
        await TransformAllAsync("Doc_CanvasSize", (layer, index, _) =>
            LayerPieces.Reframe(layer, request.Width, request.Height, offsetX, offsetY, index == 0 ? fill : null),
            SKMatrix.CreateTranslation(offsetX, offsetY), trims: true);
    }

    [RelayCommand]
    private async Task Export()
    {
        var states = LayerState.Of(_document.Tree);
        var options = await Dialogs.ShowDialogAsync(new ExportImageViewModel(_document.Metadata is not null, HasTransparency()));
        if (options is null)
        {
            return;
        }

        if (await Dialogs.PickExportPathAsync(ExportName(options.Format), options.Format) is not { } path)
        {
            return;
        }

        var metadata = _document.Metadata;
        var done = await RunBusyAsync(Loc.Format("Busy_Exporting", Path.GetFileName(path)), token =>
        {
            var flat = Compositor.Flatten(states, _document.Width, _document.Height);
            ImageExporter.Export(flat, metadata, path, options, token);
            return path;
        }, path);
        if (done is not null)
        {
            StatusMessage = Loc.Format("Status_Exported", done);
        }
    }

    /// <summary>Never proposes the name of the original photo, which would be one click away from being replaced.</summary>
    private string ExportName(ExportFormat format)
    {
        var name = _document.FilePath is { } project ? Path.GetFileNameWithoutExtension(project) : _document.Title;
        if (_document.SourceFile is not { } source)
        {
            return name;
        }

        var sameName = string.Equals(Path.GetFileNameWithoutExtension(source), name, StringComparison.OrdinalIgnoreCase);
        return sameName && FileTypes.AreSameFormat(source, ImageFormats.Extension(format)) ? Loc.Format("Export_EditedName", name) : name;
    }

    /// <summary>A solid layer at full opacity covers everything below, whatever its blend mode.</summary>
    private bool HasTransparency() => !LayerState.Of(_document.Tree).Any(Covers);

    private static bool Covers(LayerState state) => state is { IsVisible: true, Opacity: >= 1, Mask: null }
        && (state is FolderState folder ? folder.Children.Any(Covers) : IsOpaque(state.Pixels));

    private static bool IsOpaque(PixelBuffer buffer)
    {
        var pixels = buffer.Pixels;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 255)
            {
                return false;
            }
        }

        return true;
    }

    [RelayCommand]
    private void ZoomIn() => ZoomAtCenter(Viewport.NextStep(Viewport.Zoom));

    [RelayCommand]
    private void ZoomOut() => ZoomAtCenter(Viewport.PreviousStep(Viewport.Zoom));

    [RelayCommand]
    private void FitToScreen()
    {
        var (w, h) = Display.ViewSize;
        if (w > 0)
        {
            Viewport.Fit(w, h, _document.Width, _document.Height);
        }
    }

    [RelayCommand]
    private void ActualSize()
    {
        var (w, h) = Display.ViewSize;
        Viewport.Center(1, w, h, _document.Width, _document.Height);
    }

    [RelayCommand]
    private void ToggleRulers() => ShowRulers = !ShowRulers;

    private void ZoomAtCenter(double zoom)
    {
        var (w, h) = Display.ViewSize;
        Viewport.ZoomAt(zoom, w / 2, h / 2);
    }

    private void UpdateCursor(CanvasPointer input)
    {
        var x = (int)Math.Floor(input.X);
        var y = (int)Math.Floor(input.Y);
        CursorText = x >= 0 && y >= 0 && x < _document.Width && y < _document.Height ? $"{x}, {y} px" : string.Empty;
    }

    System.Windows.Input.ICommand ICanvasDocument.ZoomInCommand => ZoomInCommand;

    System.Windows.Input.ICommand ICanvasDocument.ZoomOutCommand => ZoomOutCommand;

    System.Windows.Input.ICommand ICanvasDocument.FitToScreenCommand => FitToScreenCommand;

    System.Windows.Input.ICommand ICanvasDocument.ActualSizeCommand => ActualSizeCommand;

    System.Windows.Input.ICommand ICanvasDocument.SelectAllCommand => SelectAllCommand;

    System.Windows.Input.ICommand ICanvasDocument.DeselectCommand => DeselectCommand;

    System.Windows.Input.ICommand ICanvasDocument.ClearSelectionCommand => ClearSelectionCommand;

    System.Windows.Input.ICommand ICanvasDocument.ExportCommand => ExportCommand;

    System.Windows.Input.ICommand ICanvasDocument.DuplicateCommand => DuplicateLayerCommand;

    System.Windows.Input.ICommand ICanvasDocument.GroupCommand => GroupCommand;

    System.Windows.Input.ICommand ICanvasDocument.UngroupCommand => UngroupCommand;

    System.Windows.Input.ICommand ICanvasDocument.AddPictureCommand => AddPictureCommand;

    System.Windows.Input.ICommand ICanvasDocument.CutCommand => CutCommand;

    System.Windows.Input.ICommand ICanvasDocument.CopyCommand => CopyCommand;

    System.Windows.Input.ICommand ICanvasDocument.PasteCommand => PasteCommand;
}
