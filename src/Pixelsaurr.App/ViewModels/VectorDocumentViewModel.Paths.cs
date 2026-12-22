using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Files;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Pen, pencil and text objects, node commands, booleans, placing files and export.</summary>
public sealed partial class VectorDocumentViewModel
{
    private IReadOnlyList<string>? _fonts;

    /// <summary>Pencil smoothing, 0 (follows the hand) to 100 (very smooth).</summary>
    [ObservableProperty]
    public partial double PencilSmoothing { get; set; } = 50;

    public IReadOnlyList<string> Fonts => _fonts ??= SKFontManager.Default.GetFontFamilies().Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    public bool ShowPencilOptions => ActiveTool == VectorToolKind.Pencil;

    public bool ShowNodeOptions => ActiveTool == VectorToolKind.DirectSelect;

    // ---- Paths from the pen and the pencil -------------------------------------------------------------------

    /// <summary>Adds a path given in document coordinates: closed paths take the current style, open ones only its stroke.</summary>
    public void AddPath(PathGeometry world, VectorToolKind kind, bool closed)
    {
        var layer = TargetLayer();
        var local = layer is null ? world : PathEditing.Transform(world, layer.WorldTransform.Invert());
        var style = closed ? CurrentStyle : CurrentStyle with { Fill = null, Stroke = CurrentStyle.Stroke ?? StrokeStyle.Solid(RgbaColor.Black, 1) };
        AddShape(new VectorShape(NewName(kind), local, style));
    }

    /// <summary>Fits a freehand stroke (document coordinates) with smooth curves and adds it.</summary>
    public bool AddPencilStroke(IReadOnlyList<Point2> points)
    {
        var zoom = Display.Viewport.Zoom;
        var closed = PencilTool.Closes(points, zoom);
        var tolerance = (0.5 + (Math.Clamp(PencilSmoothing, 0, 100) / 100 * 8)) / zoom;
        var nodes = CurveFitting.Fit(points, tolerance, closed);
        if (nodes.Count < 2)
        {
            return false;
        }

        AddPath(new PathGeometry([new PathFigure(nodes, closed)]), VectorToolKind.Pencil, closed);
        return true;
    }

    // ---- Text ------------------------------------------------------------------------------------------------

    /// <summary>Asks for text and places it with its first line's top at <paramref name="point"/>.</summary>
    public async Task PlaceTextAsync(Point2 point)
    {
        var dialog = new TextToolViewModel(Fonts, LastFont, LastFontSize, ToColor(CurrentStyle.Fill?.MainColor ?? RgbaColor.Black)) { SizeFormat = "0.# 'pt'" };
        if (await Dialogs.ShowDialogAsync(dialog) is not { } request)
        {
            return;
        }

        var text = ToGeometry(request, TextAlignment.Left);
        using var font = TextLayout.Font(text);
        var shape = new VectorShape(NewName(VectorToolKind.Text), text, new ShapeStyle(new SolidPaint(ToRgba(request.Color)), null))
        {
            Transform = Matrix2D.Translation(point.X, point.Y - font.Metrics.Ascent),
        };
        if (TargetLayer() is { } layer)
        {
            shape.Transform *= layer.WorldTransform.Invert();
        }

        AddShape(shape);
    }

    /// <summary>Edits a text object's content and font in the text dialog (one undo step).</summary>
    public async Task EditTextAsync(VectorShape shape)
    {
        if (shape.Geometry is not TextGeometry current || shape.IsEffectivelyLocked)
        {
            return;
        }

        var dialog = new TextToolViewModel(Fonts, current.FontFamily, current.FontSize, ToColor(shape.Style.Fill?.MainColor ?? RgbaColor.Black))
        {
            SizeFormat = "0.# 'pt'",
            Text = current.Text,
            Bold = current.Bold,
            Italic = current.Italic,
        };
        if (await Dialogs.ShowDialogAsync(dialog) is not { } request)
        {
            return;
        }

        var edit = new SceneEdit(_document, [shape]);
        shape.Geometry = ToGeometry(request, current.Alignment);
        shape.Style = shape.Style with { Fill = shape.Style.Fill is GradientPaint g ? g : new SolidPaint(ToRgba(request.Color)) };
        edit.Commit("Vec_EditText");
        SetSelection([shape]);
    }

    private string LastFont { get; set; } = SKTypeface.Default.FamilyName;

    private double LastFontSize { get; set; } = 36;

    private TextGeometry ToGeometry(TextRequest request, TextAlignment alignment)
    {
        (LastFont, LastFontSize) = (request.FontFamily, request.Size);
        return new TextGeometry(request.Text, request.FontFamily, request.Size, request.Bold, request.Italic, alignment);
    }

    public IReadOnlyList<Choice<TextAlignment>> TextAlignments { get; } =
        Enum.GetValues<TextAlignment>().Select(a => new Choice<TextAlignment>(a, Loc["TextAlign_" + a])).ToList();

    public bool ShowTextOptions => SelectedShapes().Any(s => s.Geometry is TextGeometry);

    [ObservableProperty]
    public partial string TextFontFamily { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double TextFontSize { get; set; } = 36;

    [ObservableProperty]
    public partial bool TextBold { get; set; }

    [ObservableProperty]
    public partial bool TextItalic { get; set; }

    [ObservableProperty]
    public partial Choice<TextAlignment>? SelectedTextAlignment { get; set; }

    private void RefreshTextProperties()
    {
        if (SelectedShapes().Select(s => s.Geometry).OfType<TextGeometry>().FirstOrDefault() is { } text)
        {
            // An imported drawing may use a font this computer lacks: list it, so the box does not show empty.
            if (!Fonts.Contains(text.FontFamily))
            {
                _fonts = [.. Fonts.Append(text.FontFamily).Order(StringComparer.CurrentCultureIgnoreCase)];
                OnPropertyChanged(nameof(Fonts));
            }

            TextFontFamily = text.FontFamily;
            TextFontSize = text.FontSize;
            TextBold = text.Bold;
            TextItalic = text.Italic;
            SelectedTextAlignment = TextAlignments.First(a => a.Value == text.Alignment);
        }

        OnPropertyChanged(nameof(ShowTextOptions));
    }

    private void ChangeText(Func<TextGeometry, TextGeometry> change) =>
        ChangeShapes(s => s.Geometry = s.Geometry is TextGeometry t ? change(t) : s.Geometry, "Vec_EditText");

    partial void OnTextFontFamilyChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            ChangeText(t => t with { FontFamily = value });
        }
    }

    partial void OnTextFontSizeChanged(double value) => ChangeText(t => t with { FontSize = Math.Clamp(value, 1, 2000) });

    partial void OnTextBoldChanged(bool value) => ChangeText(t => t with { Bold = value });

    partial void OnTextItalicChanged(bool value) => ChangeText(t => t with { Italic = value });

    partial void OnSelectedTextAlignmentChanged(Choice<TextAlignment>? value)
    {
        if (value is not null)
        {
            ChangeText(t => t with { Alignment = value.Value });
        }
    }

    // ---- Nodes -----------------------------------------------------------------------------------------------

    private DirectSelectTool DirectTool => (DirectSelectTool)ToolFor(VectorToolKind.DirectSelect);

    [RelayCommand]
    private void ToggleNodes() => DirectTool.ToggleSelectedNodes();

    [RelayCommand]
    private void DeleteNodes() => DirectTool.DeleteSelectedNodes();

    // ---- Booleans and convert to path ------------------------------------------------------------------------

    /// <summary>Shapes a boolean or "convert to path" works on: selected shapes and those inside selected groups (not images).</summary>
    private List<VectorShape> PathShapes() =>
        SelectedShapes().Where(s => !s.IsEffectivelyLocked && s.Geometry is not ImageGeometry).ToList();

    private List<VectorShape> AreaShapes() => PathShapes().Where(BooleanOps.HasArea).ToList();

    private bool CanCombine() => AreaShapes().Count >= 2;

    [RelayCommand(CanExecute = nameof(CanCombine))]
    private void Combine(BooleanKind kind)
    {
        var shapes = SceneOperations.InDrawOrder(_document, AreaShapes()).OfType<VectorShape>().ToList();
        if (BooleanOps.Build(_document, shapes, kind, $"{Loc["VecObj_Pen"]} {++_created}") is not { } result)
        {
            StatusMessage = Loc["Status_BooleanEmpty"];
            return;
        }

        var target = shapes[0].Parent ?? _document.Root;
        var edit = new SceneEdit(_document, groups: shapes.Select(s => s.Parent!).Append(target).Distinct());
        var anchor = shapes[^1].Parent == target ? shapes[^1] : null;
        var index = anchor is null ? target.Children.Count : target.Children.IndexOf(anchor) + 1;
        index -= target.Children.Take(index).Count(shapes.Contains);
        foreach (var shape in shapes)
        {
            shape.Parent!.Children.Remove(shape);
        }

        target.Children.Insert(Math.Clamp(index, 0, target.Children.Count), result);
        edit.Commit("Vec_Boolean_" + kind);
        SetSelection([result]);
        StatusMessage = string.Empty;
    }

    private bool CanConvertToPath() => PathShapes().Any(BooleanOps.CanConvertToPath);

    /// <summary>Turns shapes and text into editable paths that look the same.</summary>
    [RelayCommand(CanExecute = nameof(CanConvertToPath))]
    private void ConvertToPath()
    {
        var shapes = PathShapes();
        var edit = new SceneEdit(_document, shapes);
        foreach (var shape in shapes)
        {
            BooleanOps.ConvertToPath(shape);
        }

        edit.Commit("Vec_ConvertToPath");
        RefreshProperties();
    }

    // ---- Placing files ---------------------------------------------------------------------------------------

    [RelayCommand]
    private async Task AddPicture()
    {
        foreach (var path in await Dialogs.PickPicturesAsync())
        {
            await AddFileAsync(path);
        }
    }

    /// <summary>Adds an SVG (as editable objects in a group) or a raster image to the active layer, centered on the view.</summary>
    public async Task AddFileAsync(string path)
    {
        FinishGesture();
        try
        {
            if (FileTypes.Classify(path) == FileCategory.VectorImage)
            {
                var import = await Task.Run(() => SvgImporter.Load(path, VectorDocumentViewModel.ImportedNames()));
                foreach (var (id, bytes) in import.Images)
                {
                    _document.Images[id] = bytes;
                }

                var group = new VectorGroup(Path.GetFileNameWithoutExtension(path));
                foreach (var child in import.Nodes)
                {
                    group.Children.Add(child);
                }

                AddCentered(group);
                if (import.Warnings.Count > 0)
                {
                    StatusMessage = Loc.Format("Status_SvgSkipped", string.Join(", ", import.Warnings));
                }
            }
            else
            {
                var (bytes, width, height) = await Task.Run(() => EncodeImage(path));
                AddImage(bytes, width, height, Path.GetFileNameWithoutExtension(path));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ImageException)
        {
            Log.Error($"Placing {path}", ex);
            await Dialogs.ShowMessageAsync(Loc["Error_OpenTitle"], ErrorMessages.ForFile(ex, path));
        }
    }

    /// <summary>Adds a picture as an object, made smaller when it does not fit on the page.</summary>
    private void AddImage(byte[] encoded, int width, int height, string name)
    {
        var id = Guid.NewGuid().ToString("N");
        _document.Images[id] = encoded;
        var fit = Math.Min(1, Math.Min(_document.Artboard.Width * 0.8 / width, _document.Artboard.Height * 0.8 / height));
        AddCentered(new VectorShape(name, new ImageGeometry(id, width * fit, height * fit), new ShapeStyle(null, null)));
    }

    private void AddCentered(VectorNode node)
    {
        if (SceneQuery.WorldBounds(node) is { } bounds)
        {
            var (w, h) = Display.ViewSize;
            var center = w > 0 ? Display.Viewport.ToImage(w / 2, h / 2) : (X: _document.Artboard.Width / 2, Y: _document.Artboard.Height / 2);
            node.Transform *= Matrix2D.Translation(center.X - bounds.CenterX, center.Y - bounds.CenterY);
        }

        AddShape(node);
        SelectedTool = Tools[0];
    }

    /// <summary>The file's own bytes when Skia can decode them (keeps JPEG compression), otherwise a PNG of the flattened image.</summary>
    private static (byte[] Bytes, int Width, int Height) EncodeImage(string path)
    {
        var raw = File.ReadAllBytes(path);
        using (var codec = SKCodec.Create(new MemoryStream(raw)))
        {
            if (codec is not null && codec.EncodedFormat is SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp or SKEncodedImageFormat.Gif)
            {
                var size = codec.EncodedOrigin >= SKEncodedOrigin.LeftTop ? new SKSizeI(codec.Info.Height, codec.Info.Width) : codec.Info.Size;
                return (raw, size.Width, size.Height);
            }
        }

        var import = ImageImporter.Import(path);
        var flat = Compositor.Flatten(import.Layers.Select(l => new LayerState(l.Pixels, l.IsVisible, l.Opacity, l.BlendMode)).ToList(), import.Width, import.Height);
        using var pinned = new PinnedPixels(flat);
        using var image = pinned.CreateImage();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return (data.ToArray(), import.Width, import.Height);
    }

    // ---- Export ----------------------------------------------------------------------------------------------

    [RelayCommand]
    private async Task Export()
    {
        var selectionArea = HasSelection ? VectorExport.Area(_document, new VectorExportOptions(Selection: SceneOperations.Topmost(Selection))) : (Rect2?)null;
        var dialog = new VectorExportViewModel(HasSelection, _document.Artboard, selectionArea);
        if (await Dialogs.ShowDialogAsync(dialog) is not { } request)
        {
            return;
        }

        var extension = "." + request.Format.ToString().ToLowerInvariant();
        if (await Dialogs.PickSaveFileAsync(_document.Title, extension, Loc["VecExportFormat_" + request.Format]) is not { } path)
        {
            return;
        }

        var options = request.Options with { Selection = request.SelectionOnly ? SceneOperations.Topmost(Selection) : null };
        await ExportToAsync(path, request.Format, options);
    }

    /// <summary>
    /// Writes the file in the background, from a copy of the drawing, and through a temporary file, so a failed export
    /// never leaves half a file behind.
    /// </summary>
    public async Task<bool> ExportToAsync(string path, VectorExportFormat format, VectorExportOptions options)
    {
        FinishGesture();
        var (copy, nodes) = _document.Snapshot(options.Selection ?? []);
        var request = options with { Selection = options.Selection is null ? null : nodes };
        var temporary = path + ".part";
        var written = await RunBusyAsync(Loc.Format("Busy_Exporting", Path.GetFileName(path)), token =>
        {
            try
            {
                using (var stream = File.Create(temporary))
                {
                    VectorExport.Export(copy, format, request, stream);
                }

                token.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
                return path;
            }
            catch (InvalidOperationException e)
            {
                throw new ImageException(ImageError.WriteFailed, e.Message, e);
            }
            finally
            {
                File.Delete(temporary);
            }
        }, path);
        if (written is null)
        {
            return false;
        }

        StatusMessage = Loc.Format("Status_Exported", path);
        return true;
    }
}
