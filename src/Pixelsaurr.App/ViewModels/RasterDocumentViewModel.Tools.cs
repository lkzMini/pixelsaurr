using System.ComponentModel;
using Avalonia.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>An entry of the tool bar.</summary>
public sealed record ToolChoice(RasterToolKind Kind, string Tooltip, Key Shortcut)
{
    /// <summary>What the tool does and how to use it.</summary>
    public string Help => Services.Localizer.Instance["ToolHelp_" + Kind];

    public string Description => Tooltip + "\n" + Help;
}

/// <summary>Tools, colors, selection and adjustments of the raster editor.</summary>
public sealed partial class RasterDocumentViewModel : ICanvasInputHandler
{
    private static readonly Dictionary<StandardCursorType, Cursor> Cursors = [];
    private readonly Dictionary<RasterToolKind, RasterTool> _tools = [];
    private readonly LayerMover _mover = new();
    private bool _working;

    /// <summary>An effect is being tried on the picture, which has to be seen without the mark.</summary>
    private bool _hidesMark;

    public IReadOnlyList<ToolChoice> Tools { get; private set; } = [];

    public IReadOnlyList<Choice<string>> CropRatios { get; private set; } = [];

    public IReadOnlyList<Choice<ShapeKind>> ShapeKinds { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveTool), nameof(ShowBrushOptions), nameof(ShowHardness), nameof(ShowColorOptions), nameof(ShowCropOptions),
        nameof(ShowShapeOptions), nameof(ShowSelectionOptions), nameof(ShowOpacity), nameof(ShowBrushPicker), nameof(ShowHideOptions), nameof(ShowStraightenOptions), nameof(Cursor))]
    public partial ToolChoice? SelectedTool { get; set; }

    public RasterToolKind ActiveTool => SelectedTool?.Kind ?? RasterToolKind.Brush;

    private RasterTool Tool => _tools[ActiveTool];

    public bool ShowBrushOptions => ShowBrushPicker || ShowHardness || ActiveTool == RasterToolKind.Spot || CorrectsWithBrush;

    public bool ShowHardness => (ShowBrushPicker && Brush is BrushKind.HardRound or BrushKind.SoftRound or BrushKind.Smudge)
        || ActiveTool is RasterToolKind.Eraser or RasterToolKind.Clone or RasterToolKind.Hide;

    public bool ShowBrushPicker => ActiveTool == RasterToolKind.Brush;

    public bool ShowOpacity => ShowBrushPicker || ShowHardness || ActiveTool is RasterToolKind.Fill or RasterToolKind.Shape;

    public bool ShowColorOptions => ActiveTool == RasterToolKind.Fill
        || (ActiveTool == RasterToolKind.Wand && (!IsRemovingBackground || (!MarksByColor && !CorrectsWithBrush)));

    public bool ShowCropOptions => ActiveTool == RasterToolKind.Crop;

    public bool ShowShapeOptions => ActiveTool == RasterToolKind.Shape;

    public bool ShowSelectionOptions => ActiveTool is RasterToolKind.RectangleSelect or RasterToolKind.EllipseSelect or RasterToolKind.Lasso or RasterToolKind.Wand;

    [ObservableProperty]
    public partial Color Foreground { get; set; } = Colors.Black;

    [ObservableProperty]
    public partial Color Background { get; set; } = Colors.White;

    public SKColor ForegroundSk => new(Foreground.R, Foreground.G, Foreground.B, Foreground.A);

    /// <summary>Diameter in pixels.</summary>
    [ObservableProperty]
    public partial double BrushSize { get; set; } = 20;

    /// <summary>0–100.</summary>
    [ObservableProperty]
    public partial double BrushHardness { get; set; } = 80;

    /// <summary>0–100, for brush, eraser, fill and shapes.</summary>
    [ObservableProperty]
    public partial double BrushOpacity { get; set; } = 100;

    /// <summary>0–255 per channel.</summary>
    [ObservableProperty]
    public partial double FillTolerance { get; set; } = 32;

    [ObservableProperty]
    public partial bool FillContiguous { get; set; } = true;

    [ObservableProperty]
    public partial Choice<string>? CropRatio { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCropCommand), nameof(CancelCropCommand))]
    public partial bool HasCropFrame { get; set; }

    [ObservableProperty]
    public partial Choice<ShapeKind>? SelectedShape { get; set; }

    public ShapeKind ShapeKind => SelectedShape?.Value ?? ShapeKind.Rectangle;

    [ObservableProperty]
    public partial bool ShapeFilled { get; set; } = true;

    [ObservableProperty]
    public partial double StrokeWidth { get; set; } = 4;

    public string TextFont { get; private set; } = "Inter";

    public double TextSize { get; private set; } = 48;

    /// <summary>Outline of the current selection for the overlay (immutable, shared with the render thread).</summary>
    public SKPath? SelectionPath { get; private set; }

    public bool HasSelection => _document.Selection is not null;

    public Cursor? Cursor
    {
        get
        {
            var type = Tool.Cursor;
            if (!Cursors.TryGetValue(type, out var cursor))
            {
                cursor = new Cursor(type);
                Cursors[type] = cursor;
            }

            return cursor;
        }
    }

    private void InitializeTools()
    {
        Tools =
        [
            new(RasterToolKind.Move, Loc["Tool_Move"] + " (V)", Key.V),
            new(RasterToolKind.RectangleSelect, Loc["Tool_RectangleSelect"] + " (M)", Key.M),
            new(RasterToolKind.EllipseSelect, Loc["Tool_EllipseSelect"] + " (O)", Key.O),
            new(RasterToolKind.Lasso, Loc["Tool_Lasso"] + " (L)", Key.L),
            new(RasterToolKind.Wand, Loc["Tool_Wand"] + " (W)", Key.W),
            new(RasterToolKind.Brush, Loc["Tool_Brush"] + " (B)", Key.B),
            new(RasterToolKind.Eraser, Loc["Tool_Eraser"] + " (E)", Key.E),
            new(RasterToolKind.Spot, Loc["Tool_Spot"] + " (J)", Key.J),
            new(RasterToolKind.Clone, Loc["Tool_Clone"] + " (S)", Key.S),
            new(RasterToolKind.Hide, Loc["Tool_Hide"] + " (H)", Key.H),
            new(RasterToolKind.Fill, Loc["Tool_Fill"] + " (G)", Key.G),
            new(RasterToolKind.Eyedropper, Loc["Tool_Eyedropper"] + " (I)", Key.I),
            new(RasterToolKind.Text, Loc["Tool_Text"] + " (T)", Key.T),
            new(RasterToolKind.Crop, Loc["Tool_Crop"] + " (C)", Key.C),
            new(RasterToolKind.Straighten, Loc["Tool_Straighten"] + " (R)", Key.R),
            new(RasterToolKind.Shape, Loc["Tool_Shape"] + " (U)", Key.U),
        ];
        _tools[RasterToolKind.Move] = new MoveTool(this);
        _tools[RasterToolKind.RectangleSelect] = new SelectionTool(this, RasterToolKind.RectangleSelect);
        _tools[RasterToolKind.EllipseSelect] = new SelectionTool(this, RasterToolKind.EllipseSelect);
        _tools[RasterToolKind.Lasso] = new SelectionTool(this, RasterToolKind.Lasso);
        _tools[RasterToolKind.Wand] = new WandTool(this);
        _tools[RasterToolKind.Brush] = new BrushTool(this, erase: false);
        _tools[RasterToolKind.Eraser] = new BrushTool(this, erase: true);
        _tools[RasterToolKind.Spot] = new SpotTool(this);
        _tools[RasterToolKind.Clone] = new CloneTool(this);
        _tools[RasterToolKind.Hide] = new HideTool(this);
        _tools[RasterToolKind.Fill] = new FillTool(this);
        _tools[RasterToolKind.Eyedropper] = new EyedropperTool(this);
        _tools[RasterToolKind.Text] = new TextTool(this);
        _tools[RasterToolKind.Crop] = new CropTool(this);
        _tools[RasterToolKind.Straighten] = new StraightenTool(this);
        _tools[RasterToolKind.Shape] = new ShapeTool(this);
        CropRatios =
        [
            new("free", Loc["Crop_Free"]), new("original", Loc["Crop_Original"]), new("1:1", "1:1"),
            new("4:3", "4:3"), new("3:2", "3:2"), new("16:9", "16:9"),
        ];
        CropRatio = CropRatios[0];
        ShapeKinds = [.. Enum.GetValues<ShapeKind>().Select(k => new Choice<ShapeKind>(k, Loc["Shape_" + k]))];
        SelectedShape = ShapeKinds[0];
        SelectedSelectionMode = SelectionModes[0];
        SelectedHideMode = HideModes[0];
        SelectedCorrection = Corrections[0];
        Brushes = [.. Enum.GetValues<BrushKind>().Select(k => new BrushChoice(k, Loc["Brush_" + k], Loc["BrushHelp_" + k]))];
        SelectedBrush = Brushes[0];
        SelectedTool = Tools.First(t => t.Kind == RasterToolKind.Brush);
        _document.PropertyChanged += OnDocumentPropertyChanged;
        _document.PixelsChanged += (_, e) =>
        {
            _marking?.ForgetPicture();
            ScheduleThumbnails(e.Item);
            if (e.Item is RasterLayer layer)
            {
                _mover.Forget(layer.Pixels);
                ForgetSeparation(layer);
            }
        };
    }

    partial void OnSelectedToolChanging(ToolChoice? oldValue, ToolChoice? newValue)
    {
        if (oldValue is not null && _tools.TryGetValue(oldValue.Kind, out var tool))
        {
            tool.Deactivate();
        }
    }

    partial void OnSelectedToolChanged(ToolChoice? value)
    {
        FollowBackgroundMark();
        Tool.Activate();
        RedrawOverlay();
    }

    partial void OnCropRatioChanged(Choice<string>? value) => Crop?.Refit();

    private CropTool? Crop => _tools.GetValueOrDefault(RasterToolKind.Crop) as CropTool;

    partial void OnBrushSizeChanged(double value) => RedrawOverlay();

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RasterDocument.Selection))
        {
            SelectionPath = _document.Selection is null ? null : Selections.ToPath(_document.Selection);
            OnPropertyChanged(nameof(HasSelection));
            FollowBackgroundMark();
            SyncSoftness();
            DeselectCommand.NotifyCanExecuteChanged();
            ClearSelectionCommand.NotifyCanExecuteChanged();
            RemoveSelectedCommand.NotifyCanExecuteChanged();
            KeepSelectedCommand.NotifyCanExecuteChanged();
            RedrawOverlay();
        }
        else if (e.PropertyName is nameof(RasterDocument.Width) or nameof(RasterDocument.Height) && ActiveTool == RasterToolKind.Crop)
        {
            Crop?.Reset();
        }
    }

    public void RedrawOverlay() => Display.RequestRedraw();

    public void Record(IUndoableCommand? command)
    {
        if (command is not null)
        {
            Document.History.Record(command);
        }
    }

    public void SetSelection(RasterSelection? selection, string description)
    {
        if (CanEdit && selection != _document.Selection)
        {
            Execute(new SetSelectionCommand(_document, selection, description));
        }
    }

    /// <summary>Painting where the layer is hidden shows nothing, which looks like a broken tool unless it is said.</summary>
    public void WarnNothingWillShow(double x, double y)
    {
        var (px, py) = ((int)Math.Floor(x), (int)Math.Floor(y));
        if (SelectedItem is { IsMaskOn: true, Mask: { } mask } && _document.Grid.Bounds.Contains(px, py) && mask.Coverage[(py * mask.Width) + px] == 0)
        {
            Say("Status_PaintingHidden");
        }

        WarnOutsideSelection(x, y);
    }

    /// <summary>The same with painting outside the selected area, which does nothing.</summary>
    public void WarnOutsideSelection(double x, double y)
    {
        var (px, py) = ((int)Math.Floor(x), (int)Math.Floor(y));
        if (_document.Selection is { } selection && _document.Grid.Bounds.Contains(px, py) && selection.At(px, py) == 0)
        {
            Say("Status_OutsideSelection");
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ClearSelection()
    {
        if (!CanEdit || _document.Selection is not { } selection || PaintableLayer() is not { } layer)
        {
            return;
        }

        var recorder = new PixelEditRecorder(_document, layer);
        _document.NotifyPixelsChanged(layer, RasterOps.ClearSelected(recorder, selection));
        Record(recorder.Finish("Doc_ClearSelection"));
    }

    [RelayCommand]
    private void SwapColors() => (Foreground, Background) = (Background, Foreground);

    [RelayCommand]
    private void ResetColors() => (Foreground, Background) = (Colors.Black, Colors.White);

    /// <summary>Paints a path (shape, text outline) with the foreground color as one undo step.</summary>
    public void PaintPath(SKPath path, SKPaint style, string description, SKColor? color = null, double? opacity = null)
    {
        if (PaintableLayer() is not { } layer)
        {
            return;
        }

        var recorder = new PixelEditRecorder(_document, layer);
        using (var stroke = new PaintStroke(recorder, _document.Selection, color ?? ForegroundSk, opacity ?? BrushOpacity / 100, erase: false))
        {
            _document.NotifyPixelsChanged(layer, stroke.DrawPath(path, style));
        }

        Record(recorder.Finish(description));
    }

    public async Task FillAtAsync(int x, int y)
    {
        if (!CanEdit || x < 0 || y < 0 || x >= _document.Width || y >= _document.Height || PaintableLayer() is not { } layer)
        {
            return;
        }

        WarnNothingWillShow(x, y);
        _working = true;
        try
        {
            var (selection, color, opacity, tolerance, contiguous) = (_document.Selection, ForegroundSk, BrushOpacity / 100, (int)FillTolerance, FillContiguous);
            var recorder = new PixelEditRecorder(_document, layer);
            var rect = await Task.Run(() =>
            {
                var (mask, bounds) = RasterOps.FloodRegion(layer.Pixels, x, y, tolerance, contiguous);
                using var stroke = new PaintStroke(recorder, selection, color, opacity, erase: false);
                return stroke.AddMask(mask, bounds);
            });
            _document.NotifyPixelsChanged(layer, rect);
            Record(recorder.Finish("Doc_Fill"));
        }
        finally
        {
            _working = false;
        }
    }

    /// <summary>Covers what was painted over with what surrounds it.</summary>
    public async Task HealAsync(IReadOnlyList<SKPoint> path)
    {
        if (!CanEdit || PaintableLayer() is not { } layer)
        {
            return;
        }

        _working = true;
        try
        {
            var (selection, size) = (_document.Selection, BrushSize);
            var recorder = new PixelEditRecorder(_document, layer);
            _document.NotifyPixelsChanged(layer, await Task.Run(() => SpotHealer.Heal(recorder, path, size, selection)));
            Record(recorder.Finish("Doc_Heal"));
        }
        finally
        {
            _working = false;
        }
    }

    public void CloneSourceChanged() => OnPropertyChanged(nameof(NextStep));

    public void PickColor(double x, double y, bool background)
    {
        var sampled = RasterOps.Sample(LayerState.Of(_document.Tree), _document.Width, _document.Height, (int)Math.Floor(x), (int)Math.Floor(y));
        if (sampled is not { Alpha: > 0 } c)
        {
            return;
        }

        var color = Color.FromRgb(c.Red, c.Green, c.Blue);
        if (background)
        {
            Background = color;
        }
        else
        {
            Foreground = color;
        }
    }

    /// <summary>What the move tool takes along: the chosen layers and folders or, with an area selected, one layer to take it from.</summary>
    public IReadOnlyList<RasterItem> MovableItems()
    {
        if (_document.Selection is not null)
        {
            return PaintableLayer() is { } layer ? [layer] : [];
        }

        return ChangeableItems();
    }

    /// <summary>Moves layers and folders, or the selected pixels of a layer with the selection, as one undo step.</summary>
    public async Task MoveContentAsync(IReadOnlyList<RasterItem> items, int dx, int dy, bool isNudge = false)
    {
        var nodes = _document.Tree.Outermost(items).All().Select(n => n.Item).ToList();
        if ((dx == 0 && dy == 0) || !CanEdit || nodes.Count == 0)
        {
            return;
        }

        _working = true;
        try
        {
            var selection = _document.Selection;
            var (w, h) = (_document.Width, _document.Height);
            var (moved, after, origins) = await Task.Run(() =>
            {
                var result = new Dictionary<RasterItem, RasterItem>();
                var follows = selection;
                var from = new List<object>();
                foreach (var item in nodes)
                {
                    if (item is RasterLayer layer)
                    {
                        var content = _mover.Move(layer.Pixels, layer.Outside, selection, dx, dy, layer.Mask);
                        result[item] = layer.WithPixels(content.Pixels, content.Outside, content.Mask);
                        if (selection is null)
                        {
                            LayerTransform.Follow(layer, result[item], Matrix2D.Translation(dx, dy));
                        }

                        follows = content.Selection;
                        from.Add(content.Origin);
                    }
                    else if (item is RasterFolder { Mask: { } mask } folder)
                    {
                        result[item] = folder.WithMask(LayerPieces.Shift(mask, dx, dy));
                        LayerTransform.Follow(folder, result[item], Matrix2D.Translation(dx, dy));
                    }
                }

                return (result, follows, from);
            });
            Execute(new ReplaceLayersCommand(_document, _document.Tree.Replace(i => moved.GetValueOrDefault(i, i)), w, h, "Doc_Move")
            {
                SelectionAfter = after,
                MergeKey = isNudge ? new NudgeKey(origins) : null,
            });
        }
        finally
        {
            _working = false;
        }
    }

    public Task MoveContentAsync(RasterItem item, int dx, int dy, bool isNudge = false) => MoveContentAsync([item], dx, dy, isNudge);

    /// <summary>The same things being nudged again.</summary>
    private sealed class NudgeKey(List<object> origins)
    {
        private List<object> Origins => origins;

        public override bool Equals(object? obj) => obj is NudgeKey other && other.Origins.SequenceEqual(Origins);

        public override int GetHashCode() => origins.Count;
    }

    public async Task AddTextAsync(double x, double y)
    {
        if (!CanEdit)
        {
            return;
        }

        var fonts = SKFontManager.Default.GetFontFamilies().Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var request = await Dialogs.ShowDialogAsync(new TextToolViewModel(fonts, TextFont, TextSize, Foreground));
        if (request is null)
        {
            return;
        }

        (TextFont, TextSize) = (request.FontFamily, request.Size);
        using var typeface = SKTypeface.FromFamilyName(request.FontFamily,
            request.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal,
            request.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        using var font = new SKFont(typeface, (float)request.Size);
        using var path = new SKPath();
        var baseline = (float)y - font.Metrics.Ascent;
        foreach (var line in request.Text.Split('\n'))
        {
            using var linePath = font.GetTextPath(line, new SKPoint((float)x, baseline));
            path.AddPath(linePath);
            baseline += font.Spacing;
        }

        path.Offset(Inside(path.Bounds.Left, path.Bounds.Right, _document.Width), Inside(path.Bounds.Top, path.Bounds.Bottom, _document.Height));
        var c = request.Color;
        var layer = new RasterLayer(LayerNameFor(request.Text), new PixelBuffer(_document.Width, _document.Height));
        using (var pinned = new PinnedPixels(layer.Pixels))
        using (var surface = pinned.CreateSurface())
        using (var paint = new SKPaint { IsAntialias = true, Color = new SKColor(c.R, c.G, c.B, c.A) })
        {
            surface.Canvas.DrawPath(path, paint);
            surface.Flush();
        }

        InsertAboveSelected(layer, "Doc_Text", select: true);
        Say("Status_TextAdded");
    }

    /// <summary>How far to shift something that sticks out of the image, when it is small enough to fit.</summary>
    private static float Inside(float start, float end, int size) =>
        end - start > size ? 0 : end > size ? size - end : start < 0 ? -start : 0;

    private static string LayerNameFor(string text)
    {
        const int Longest = 24;
        var line = text.Trim().Split('\n')[0].Trim();
        return line.Length <= Longest ? line : line[..Longest].TrimEnd() + "…";
    }

    public void CropChanged() => HasCropFrame = Crop is { HasFrame: true };

    /// <summary>Width/height ratio for the crop frame, turned for a portrait one; null when it is free.</summary>
    public double? CropRatioValue(bool portrait)
    {
        double? ratio = CropRatio?.Value switch
        {
            "original" when CropArea() is { IsEmpty: false } area => (double)area.Width / area.Height,
            "1:1" => 1,
            "4:3" => 4.0 / 3,
            "3:2" => 3.0 / 2,
            "16:9" => 16.0 / 9,
            _ => null,
        };
        return ratio is { } r && CropRatio?.Value != "original" && portrait ? 1 / r : ratio;
    }

    [RelayCommand(CanExecute = nameof(HasCropFrame))]
    private Task ApplyCrop() => Crop?.Apply() ?? Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasCropFrame))]
    private void CancelCrop() => Crop?.Reset();

    public Task CropAsync(PixelRect rect)
    {
        rect = rect.Intersect(new PixelRect(0, 0, _document.Width, _document.Height));
        if (!EditsWholeImage && !rect.IsEmpty)
        {
            CropItems(rect);
            return Task.CompletedTask;
        }

        return rect.IsEmpty || (rect.Width == _document.Width && rect.Height == _document.Height)
            ? Task.CompletedTask
            : TransformAllAsync("Doc_Crop", (layer, _, _) => LayerPieces.Crop(layer, rect), SKMatrix.CreateTranslation(-rect.X, -rect.Y), keepsSelection: false, trims: true);
    }

    /// <summary>Degrees, clockwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTurned))]
    [NotifyCanExecuteChangedFor(nameof(ApplyStraightenCommand), nameof(CancelStraightenCommand))]
    public partial double StraightenAngle { get; set; }

    public bool IsTurned => StraightenAngle != 0;

    public bool ShowStraightenOptions => ActiveTool == RasterToolKind.Straighten;

    partial void OnStraightenAngleChanged(double value)
    {
        var angle = Math.Clamp(value, -45, 45);
        if (angle != value)
        {
            StraightenAngle = angle;
            return;
        }

        if (angle != 0 && !CanChangeScope())
        {
            StraightenAngle = 0;
            return;
        }

        PreviewTilt(angle);
    }

    [RelayCommand(CanExecute = nameof(IsTurned))]
    private async Task ApplyStraighten()
    {
        var angle = StraightenAngle;
        if (EditsWholeImage)
        {
            await TransformAllAsync("Doc_Straighten", (layer, _, token) => Straightening.Apply(layer, angle, token),
                Straightening.Matrix(_document.Width, _document.Height, angle), keepsSelection: false, trims: true);
        }
        else if (CanChangeScope() && TiltOf(_selectedItems, angle) is { } tilt)
        {
            await TransformItemsAsync(_selectedItems, tilt, "Doc_StraightenLayer");
        }

        StraightenAngle = 0;
    }

    [RelayCommand(CanExecute = nameof(IsTurned))]
    private void CancelStraighten() => StraightenAngle = 0;

    [RelayCommand]
    private async Task Adjust(AdjustmentKind kind)
    {
        if (!CanEdit || await LayersToAdjustAsync() is not { Count: > 0 } layers)
        {
            return;
        }

        await AdjustAsync(layers, kind, _document.Selection, "Adjust_" + kind, leavesMark: false);
    }

    /// <summary>Adjusts what is inside <paramref name="selection"/> of each layer; false when the user left it as it was.</summary>
    /// <param name="leavesMark">The mark of the background was there for this, and goes away in the same step.</param>
    private async Task<bool> AdjustAsync(IReadOnlyList<RasterLayer> layers, AdjustmentKind kind, RasterSelection? selection, string description, bool leavesMark)
    {
        var rect = selection?.Bounds ?? new PixelRect(0, 0, _document.Width, _document.Height);
        var measured = MeasureTogether(layers, kind, rect);
        List<AdjustedLayer> parts = [.. layers.Select(l => (Layer: l, Rect: Adjustments.OnlyColors(kind) ? rect.Intersect(l.Pixels.Painted) : rect)).Where(p => !p.Rect.IsEmpty)
            .Select(p => new AdjustedLayer(p.Layer, new PixelBuffer(p.Rect.Width, p.Rect.Height, PixelCopy.Read(p.Layer.Pixels, p.Rect)), p.Rect, p.Layer.Pixels.Version))];

        // Asked before the preview, which makes them old.
        var sources = layers.ToDictionary(l => l, l => selection is null && Adjustments.OnlyColors(kind) ? l.Source : null);
        var preview = new AdjustmentPreview(_document, parts, kind, selection);
        double[]? values = [];
        if (Adjustments.Parameters(kind).Count > 0)
        {
            var dialog = new AdjustmentViewModel(kind);
            dialog.Changed += (_, _) =>
            {
                if (dialog.Preview)
                {
                    preview.Schedule([.. dialog.Values, .. measured]);
                }
                else
                {
                    _ = preview.RestoreAsync();
                }
            };
            preview.Schedule([.. dialog.Values, .. measured]);
            values = await Dialogs.ShowDialogAsync(dialog) is { } chosen ? [.. chosen, .. measured] : null;
        }

        if (values is null)
        {
            await preview.RestoreAsync();
            return false;
        }

        IsBusy = true;
        BusyText = Loc["Busy_Working"];
        try
        {
            await preview.FinishAsync(values);
            var steps = new List<IUndoableCommand>();
            foreach (var layer in layers)
            {
                if (parts.Find(p => p.Layer == layer) is { } part && !PixelCopy.Read(layer.Pixels, part.Rect).AsSpan().SequenceEqual(part.Source.Pixels))
                {
                    steps.Add(PixelEditCommand.FromRegion(_document, layer, part.Rect, part.Source, part.Version, description));
                }

                if (selection is null && await Task.Run(() => AdjustOutside(layer.Outside, kind, values)) is { } outside)
                {
                    steps.Add(new SetOutsideCommand(layer, layer.Outside, outside, description));
                    layer.Outside = outside;
                }

                if (sources[layer] is { } source && steps.Count > 0)
                {
                    var original = new PixelBuffer(source.Pixels.Width, source.Pixels.Height);
                    await Task.Run(() => Adjustments.Apply(kind, values, source.Pixels, original, new PixelRect(0, 0, original.Width, original.Height), null));
                    layer.Source = (source with { Pixels = original }).At(source.Place, layer);
                    steps.Add(new SetSourceCommand(layer, source, layer.Source, description));
                }
            }

            if (leavesMark)
            {
                var leave = new SetSelectionCommand(_document, null, description);
                leave.Execute();
                steps.Add(leave);
            }

            if (steps.Count > 0)
            {
                Record(steps.Count == 1 ? steps[0] : new CompositeCommand(description, steps));
            }

            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>What an adjustment looks at to choose its values: the layers as they are seen together, so that all change the same.</summary>
    private static double[] MeasureTogether(IReadOnlyList<RasterLayer> layers, AdjustmentKind kind, PixelRect rect) => kind != AdjustmentKind.Improve
        ? []
        : Adjustments.Measure(kind, layers is [var only]
            ? new PixelBuffer(rect.Width, rect.Height, PixelCopy.Read(only.Pixels, rect))
            : Compositor.Flatten([.. layers.Select(LayerState.Of)], rect));

    /// <summary>An adjustment of the whole layer also reaches what is outside the canvas; null when it changes nothing there.</summary>
    private static List<LayerPiece>? AdjustOutside(IReadOnlyList<LayerPiece> outside, AdjustmentKind kind, double[] values)
    {
        if (kind == AdjustmentKind.Vignette)
        {
            return null;
        }

        var adjusted = outside.Select(piece =>
        {
            var pixels = new PixelBuffer(piece.Pixels.Width, piece.Pixels.Height);
            Adjustments.Apply(kind, values, piece.Pixels, pixels, new PixelRect(0, 0, pixels.Width, pixels.Height), null);
            return piece with { Pixels = pixels };
        }).ToList();
        return adjusted.Zip(outside).All(p => p.First.Pixels.Pixels.AsSpan().SequenceEqual(p.Second.Pixels.Pixels)) ? null : adjusted;
    }

    void ICanvasInputHandler.PointerPressed(CanvasPointer input)
    {
        UpdateCursor(input);
        if (CanEdit && (!input.IsRightButton || ActiveTool == RasterToolKind.Eyedropper))
        {
            Tool.Pressed(input);
        }
    }

    void ICanvasInputHandler.PointerMoved(CanvasPointer input, bool isPressed)
    {
        UpdateCursor(input);
        Tool.Moved(input, isPressed);
    }

    void ICanvasInputHandler.PointerReleased(CanvasPointer input)
    {
        UpdateCursor(input);
        Tool.Released(input);
    }

    void ICanvasInputHandler.PointerLeft()
    {
        CursorText = string.Empty;
        Tool.PointerLeft();
        RedrawOverlay();
    }

    void ICanvasInputHandler.KeyDown(KeyEventArgs e)
    {
        if (CanEdit && Tool.Key(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (Tools.FirstOrDefault(t => t.Shortcut == e.Key) is { } tool)
        {
            SelectedTool = tool;
            e.Handled = true;
            return;
        }

        e.Handled = true;
        switch (e.Key)
        {
            case Key.X:
                SwapColors();
                break;
            case Key.D:
                ResetColors();
                break;
            case Key.OemOpenBrackets:
                BrushSize = Math.Max(1, Math.Round(BrushSize / 1.2));
                break;
            case Key.OemCloseBrackets:
                BrushSize = Math.Min(1000, Math.Round((BrushSize * 1.2) + 1));
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    ICanvasOverlay? ICanvasInputHandler.CreateOverlay(Viewport viewport)
    {
        var overlay = new RasterOverlay(viewport);
        if (IsRemovingBackground && !_hidesMark)
        {
            overlay.Tint(MarkedArea(), _document.Width, _document.Height, [.. MarkStrokes()]);
        }

        if (!_hidesMark && (_markPreview?.Path ?? SelectionPath) is { } path && !(ActiveTool == RasterToolKind.Move && Display.HasPreview))
        {
            overlay.Outline(path);
        }

        Tool.DrawOverlay(overlay);
        return overlay.IsEmpty ? null : overlay;
    }
}

/// <summary>A layer being adjusted, with what it had in <paramref name="Rect"/> before.</summary>
internal sealed record AdjustedLayer(RasterLayer Layer, PixelBuffer Source, PixelRect Rect, long Version);

/// <summary>
/// Live preview of an adjustment on some layers: recomputes in the background, cancelling a run that is overtaken
/// by newer slider values, and restores the original pixels on cancel.
/// </summary>
internal sealed class AdjustmentPreview(RasterDocument document, IReadOnlyList<AdjustedLayer> parts, AdjustmentKind kind, RasterSelection? selection)
{
    private double[]? _latest;
    private double[]? _applied;
    private CancellationTokenSource? _cancel;
    private Task? _loop;

    public void Schedule(double[] values)
    {
        _latest = values;
        _cancel?.Cancel();
        _loop ??= LoopAsync();
    }

    public async Task FinishAsync(double[] values)
    {
        if (_applied is null || !_applied.SequenceEqual(values))
        {
            Schedule(values);
        }

        await SettleAsync();
    }

    public async Task RestoreAsync()
    {
        _latest = null;
        _cancel?.Cancel();
        await SettleAsync();
        _applied = null;
        foreach (var part in parts)
        {
            PixelCopy.Write(part.Layer.Pixels, part.Rect, part.Source.Pixels);
            document.NotifyPixelsChanged(part.Layer, part.Rect, part.Version);
        }
    }

    private async Task SettleAsync()
    {
        while (_loop is { } loop)
        {
            await loop;
        }
    }

    private async Task LoopAsync()
    {
        while (_latest is { } values)
        {
            _latest = null;
            using var cancel = new CancellationTokenSource();
            _cancel = cancel;
            try
            {
                await Task.Run(() =>
                {
                    foreach (var part in parts)
                    {
                        Adjustments.Apply(kind, values, part.Source, part.Layer.Pixels, part.Rect, selection, cancel.Token);
                    }
                }, cancel.Token);
                _applied = values;
                foreach (var part in parts)
                {
                    document.NotifyPixelsChanged(part.Layer, part.Rect);
                }
            }
            catch (OperationCanceledException)
            {
                _applied = null;
            }
            finally
            {
                _cancel = null;
            }
        }

        _loop = null;
    }
}
