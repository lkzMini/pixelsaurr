using System.Collections.ObjectModel;
using System.ComponentModel;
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
    private bool _syncingLayer;
    private bool _rebuildingList;
    private int _selectedIndex = -1;

    public RasterDocumentViewModel(RasterDocument document, string embeddedMediaDirectory, IDialogService dialogs)
        : base(document, embeddedMediaDirectory, dialogs)
    {
        _document = document;
        Display = new RasterDisplay(document);
        BlendModes = [.. Enum.GetValues<BlendMode>().Select(m => new Choice<BlendMode>(m, Loc["Blend_" + m]))];
        document.Layers.CollectionChanged += (_, _) => OnLayersChanged();
        Viewport.Changed += (_, _) => OnPropertyChanged(nameof(ZoomText));
        SelectedLayer = document.Layers.LastOrDefault();
        OnLayersChanged();
        InitializeTools();
        InitializeHints();
        InitializeBefore();
    }

    public RasterDocument Raster => _document;

    public RasterDisplay Display { get; }

    public Viewport Viewport { get; } = new();

    public ObservableCollection<RasterLayer> Layers => _document.Layers;

    /// <summary>Layers in panel order (top layer first).</summary>
    public ObservableCollection<RasterLayer> LayersTopFirst { get; } = [];

    public IReadOnlyList<Choice<BlendMode>> BlendModes { get; }

    public override string KindLabel => Loc["Doc_KindRaster"];

    public override string Summary => Loc.Format("Doc_SizePx", _document.Width, _document.Height);

    public string ZoomText => $"{Viewport.Zoom * 100:0.#} %";

    [ObservableProperty]
    public partial string CursorText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowRulers { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedLayer))]
    [NotifyCanExecuteChangedFor(nameof(DeleteLayerCommand), nameof(DuplicateLayerCommand), nameof(MoveLayerUpCommand),
        nameof(MoveLayerDownCommand), nameof(MergeDownCommand), nameof(EditEffectsCommand))]
    public partial RasterLayer? SelectedLayer { get; set; }

    public bool HasSelectedLayer => SelectedLayer is not null;

    [ObservableProperty]
    public partial double SelectedOpacity { get; set; } = 100;

    [ObservableProperty]
    public partial Choice<BlendMode>? SelectedBlend { get; set; }

    [ObservableProperty]
    public partial string SelectedName { get; set; } = string.Empty;

    public override void Close()
    {
        foreach (var tool in _tools.Values.OfType<IDisposable>())
        {
            tool.Dispose();
        }

        Display.Dispose();
    }

    private void OnLayersChanged()
    {
        var selected = SelectedLayer;
        var index = _selectedIndex;
        _rebuildingList = true;
        LayersTopFirst.Clear();
        foreach (var layer in Layers.Reverse())
        {
            LayersTopFirst.Add(layer);
        }

        _rebuildingList = false;
        SelectedLayer = selected is not null && Layers.Contains(selected)
            ? selected
            : Layers.Count == 0 ? null : Layers[Math.Clamp(index, 0, Layers.Count - 1)];
        OnPropertyChanged(nameof(SelectedLayer));
        OnPropertyChanged(nameof(Summary));
        MergeDownCommand.NotifyCanExecuteChanged();
        FlattenCommand.NotifyCanExecuteChanged();
        DeleteLayerCommand.NotifyCanExecuteChanged();
        MoveLayerUpCommand.NotifyCanExecuteChanged();
        MoveLayerDownCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedLayerChanging(RasterLayer? oldValue, RasterLayer? newValue)
    {
        if (!_rebuildingList && newValue is not null)
        {
            _selectedIndex = Layers.IndexOf(newValue);
        }
    }

    partial void OnSelectedLayerChanged(RasterLayer? oldValue, RasterLayer? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnSelectedLayerPropertyChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnSelectedLayerPropertyChanged;
        }

        SyncSelectedLayer();
    }

    private void OnSelectedLayerPropertyChanged(object? sender, PropertyChangedEventArgs e) => SyncSelectedLayer();

    private void SyncSelectedLayer()
    {
        _syncingLayer = true;
        SelectedOpacity = Math.Round((SelectedLayer?.Opacity ?? 1) * 100);
        SelectedBlend = BlendModes.FirstOrDefault(b => b.Value == (SelectedLayer?.BlendMode ?? BlendMode.Normal));
        SelectedName = SelectedLayer?.Name ?? string.Empty;
        _syncingLayer = false;
        SyncHidden();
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

    partial void OnSelectedOpacityChanged(double value)
    {
        if (!_syncingLayer && CanEdit && SelectedLayer is { } layer && Math.Abs(layer.Opacity - (value / 100)) > 1e-9)
        {
            Execute(new SetPropertyCommand<double>(layer, nameof(RasterLayer.Opacity), v => layer.Opacity = v, layer.Opacity, Math.Clamp(value / 100, 0, 1), "Doc_LayerOpacity"));
        }
    }

    partial void OnSelectedBlendChanged(Choice<BlendMode>? value)
    {
        if (!_syncingLayer && CanEdit && SelectedLayer is { } layer && value is not null && layer.BlendMode != value.Value)
        {
            Execute(new SetPropertyCommand<BlendMode>(layer, nameof(RasterLayer.BlendMode), v => layer.BlendMode = v, layer.BlendMode, value.Value, "Doc_LayerBlend"));
        }
    }

    partial void OnSelectedNameChanged(string value)
    {
        if (!_syncingLayer && CanEdit && SelectedLayer is { } layer && !string.IsNullOrWhiteSpace(value) && layer.Name != value)
        {
            Execute(new SetPropertyCommand<string>(layer, nameof(RasterLayer.Name), v => layer.Name = v, layer.Name, value, "Doc_LayerRename"));
        }
    }

    [RelayCommand]
    private void AddLayer()
    {
        if (CanEdit)
        {
            InsertAboveSelected(new RasterLayer(NewLayerName(), new PixelBuffer(_document.Width, _document.Height)), "Doc_AddLayer");
        }
    }

    private string NewLayerName() => Enumerable.Range(Layers.Count + 1, Layers.Count + 1)
        .Select(n => Loc.Format("Doc_LayerN", n)).First(name => Layers.All(l => l.Name != name));

    private void InsertAboveSelected(RasterLayer layer, string description)
    {
        var index = SelectedLayer is { } selected ? Layers.IndexOf(selected) + 1 : Layers.Count;
        Execute(new InsertItemCommand<RasterLayer>(Layers, index, layer, description, layer.Buffers.Sum(b => b.ByteCount)));
        SelectedLayer = layer;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedLayer))]
    private void DuplicateLayer()
    {
        if (SelectedLayer is not { } source || !CanEdit)
        {
            return;
        }

        var copy = source.WithPixels(source.Pixels.Clone(), source.Outside, source.Mask?.Clone(), Loc.Format("Doc_LayerCopy", source.Name));
        Execute(new InsertItemCommand<RasterLayer>(Layers, Layers.IndexOf(source) + 1, copy, "Doc_DuplicateLayer", copy.Pixels.ByteCount));
        SelectedLayer = copy;
    }

    private bool CanDeleteLayer() => SelectedLayer is not null && Layers.Count > 1;

    [RelayCommand(CanExecute = nameof(CanDeleteLayer))]
    private void DeleteLayer()
    {
        if (SelectedLayer is not { } layer || !CanEdit)
        {
            return;
        }

        if (layer.IsLocked)
        {
            Say("Status_LayerLocked");
            return;
        }

        var index = Layers.IndexOf(layer);
        Execute(new RemoveItemCommand<RasterLayer>(Layers, index, "Doc_DeleteLayer"));
        SelectedLayer = Layers[Math.Max(0, index - 1)];
    }

    private bool CanMoveUp() => SelectedLayer is { } layer && Layers.IndexOf(layer) < Layers.Count - 1;

    private bool CanMoveDown() => SelectedLayer is { } layer && Layers.IndexOf(layer) > 0;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveLayerUp() => MoveSelected(+1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveLayerDown() => MoveSelected(-1);

    private void MoveSelected(int delta)
    {
        if (SelectedLayer is not { } layer || !CanEdit)
        {
            return;
        }

        var index = Layers.IndexOf(layer);
        Execute(new MoveItemCommand<RasterLayer>(Layers, index, index + delta, "Doc_MoveLayer"));
        SelectedLayer = layer;
    }

    [RelayCommand]
    private void ToggleVisible(RasterLayer layer)
    {
        if (CanEdit)
        {
            Execute(new SetPropertyCommand<bool>(layer, nameof(RasterLayer.IsVisible), v => layer.IsVisible = v, layer.IsVisible, !layer.IsVisible, "Doc_LayerVisibility"));
        }
    }

    [RelayCommand]
    private void ToggleLocked(RasterLayer layer)
    {
        if (CanEdit)
        {
            Execute(new SetPropertyCommand<bool>(layer, nameof(RasterLayer.IsLocked), v => layer.IsLocked = v, layer.IsLocked, !layer.IsLocked, "Doc_LayerLock"));
        }
    }

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private async Task MergeDown()
    {
        if (!CanEdit || SelectedLayer is not { } upper || Layers.IndexOf(upper) is var index && index < 1)
        {
            return;
        }

        var lower = Layers[index - 1];
        if (upper.IsLocked || lower.IsLocked)
        {
            Say("Status_MergeLocked");
            return;
        }

        if (!upper.IsVisible || !lower.IsVisible)
        {
            Say("Status_MergeHidden");
            return;
        }

        var merged = await RunBusyAsync(Loc["Busy_Working"], _ => Compositor.MergeDown(upper, lower));
        if (merged is null)
        {
            return;
        }

        var after = Layers.Where(l => l != upper).Select(l => l == lower ? merged : l).ToList();
        Execute(new ReplaceLayersCommand(_document, after, _document.Width, _document.Height, "Doc_MergeDown"));
        SelectedLayer = merged;
    }

    private bool CanFlatten() => Layers.Count > 1;

    [RelayCommand(CanExecute = nameof(CanFlatten))]
    private async Task Flatten()
    {
        if (!CanEdit)
        {
            return;
        }

        var states = Layers.Select(LayerState.Of).ToArray();
        var name = Layers[0].Name;
        var hidden = states.Any(s => !s.IsVisible);
        var flat = await RunBusyAsync(Loc["Busy_Working"], _ => new RasterLayer(name, Compositor.Flatten(states, _document.Width, _document.Height)));
        if (flat is null)
        {
            return;
        }

        Execute(new ReplaceLayersCommand(_document, [flat], _document.Width, _document.Height, "Doc_Flatten"));
        SelectedLayer = flat;
        if (hidden)
        {
            Say("Status_FlattenHidden");
        }
    }

    /// <summary>
    /// Applies the same change to every layer as one undo step. <paramref name="selection"/> takes the
    /// selected area to its new place; without it, nothing stays selected.
    /// </summary>
    private async Task TransformAllAsync(string description, Func<RasterLayer, int, CancellationToken, RasterLayer> transform, SKMatrix? selection = null)
    {
        if (!CanEdit)
        {
            return;
        }

        var layers = Layers.ToArray();
        var result = await RunBusyAsync(Loc["Busy_Working"], token =>
            layers.Select((layer, index) =>
            {
                token.ThrowIfCancellationRequested();
                return transform(layer, index, token);
            }).ToList());
        if (result is null || result.Count == 0)
        {
            return;
        }

        var selectedIndex = SelectedLayer is { } selected ? Array.IndexOf(layers, selected) : -1;
        var (width, height) = (result[0].Pixels.Width, result[0].Pixels.Height);
        Execute(new ReplaceLayersCommand(_document, result, width, height, description)
        {
            SelectionAfter = selection is { } matrix ? Selections.Transform(_document.Selection, matrix, width, height) : null,
        });
        SelectedLayer = selectedIndex >= 0 ? result[selectedIndex] : result[^1];
        FitToScreen();
    }

    private Task TurnAsync(string description, Func<PixelBuffer, PixelBuffer> turn, SKMatrix matrix) =>
        TransformAllAsync(description, (layer, _, _) => LayerPieces.Transform(layer, turn, matrix), matrix);

    [RelayCommand]
    private Task RotateClockwise() => TurnAsync("Doc_Rotate", b => RasterTransforms.Rotate(b, RotateAngle.Clockwise90),
        new SKMatrix(0, -1, _document.Height, 1, 0, 0, 0, 0, 1));

    [RelayCommand]
    private Task RotateCounterClockwise() => TurnAsync("Doc_Rotate", b => RasterTransforms.Rotate(b, RotateAngle.CounterClockwise90),
        new SKMatrix(0, 1, 0, -1, 0, _document.Width, 0, 0, 1));

    [RelayCommand]
    private Task Rotate180() => TurnAsync("Doc_Rotate", b => RasterTransforms.Rotate(b, RotateAngle.Half),
        new SKMatrix(-1, 0, _document.Width, 0, -1, _document.Height, 0, 0, 1));

    [RelayCommand]
    private Task FlipHorizontal() => TurnAsync("Doc_Flip", RasterTransforms.FlipHorizontal,
        new SKMatrix(-1, 0, _document.Width, 0, 1, 0, 0, 0, 1));

    [RelayCommand]
    private Task FlipVertical() => TurnAsync("Doc_Flip", RasterTransforms.FlipVertical,
        new SKMatrix(1, 0, 0, 0, -1, _document.Height, 0, 0, 1));

    [RelayCommand]
    private async Task ResizeImage()
    {
        var request = await Dialogs.ShowDialogAsync(new ResizeViewModel(Loc["Resize_Title"], _document.Width, _document.Height, showMethod: true));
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
            SKMatrix.CreateTranslation(offsetX, offsetY));
    }

    [RelayCommand]
    private async Task Export()
    {
        var states = Layers.Select(LayerState.Of).ToArray();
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
    private bool HasTransparency() => !Layers.Any(l => l.IsVisible && l.Opacity >= 1 && (l.Mask is null || !l.IsMaskOn) && IsOpaque(l.Pixels));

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

    System.Windows.Input.ICommand ICanvasDocument.AddPictureCommand => AddPictureCommand;

    System.Windows.Input.ICommand ICanvasDocument.CutCommand => CutCommand;

    System.Windows.Input.ICommand ICanvasDocument.CopyCommand => CopyCommand;

    System.Windows.Input.ICommand ICanvasDocument.PasteCommand => PasteCommand;
}
