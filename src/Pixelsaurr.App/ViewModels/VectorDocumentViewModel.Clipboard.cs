using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Cut, copy and paste: objects stay editable between illustrations and are a picture everywhere else.</summary>
public sealed partial class VectorDocumentViewModel
{
    private const double PasteStep = 10;
    private const double MaxCopiedSide = 4096;

    private CopiedObjects? _lastPasted;
    private int _timesPasted;

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private async Task Copy()
    {
        FinishGesture();
        var nodes = SceneOperations.InDrawOrder(_document, SceneOperations.Topmost(_selection));
        if (nodes.Count == 0)
        {
            return;
        }

        var copies = nodes.Select(n =>
        {
            var copy = n.CloneNode();
            copy.Transform = n.WorldTransform;
            return copy;
        }).ToList();
        var images = ShapesIn(copies).Select(s => s.Geometry).OfType<ImageGeometry>().Select(g => g.ImageId).Distinct()
            .Where(_document.Images.ContainsKey).ToDictionary(id => id, id => _document.Images[id]);
        var (snapshot, counterparts) = _document.Snapshot(nodes);
        var picture = await RunBusyAsync(Loc["Busy_Working"], _ => Draw(snapshot, counterparts));
        await Dialogs.CopyAsync(new ClipboardContent(picture, Objects: new CopiedObjects(copies, images)));
        Say("Status_Copied");
    }

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private async Task Cut()
    {
        FinishGesture();
        if (_selection.All(n => n.IsEffectivelyLocked))
        {
            Say("Status_ObjectLocked");
            return;
        }

        SetSelection(_selection.Where(n => !n.IsEffectivelyLocked));
        var nodes = _selection;
        await Copy();
        SceneOperations.Delete(_document, nodes, "Doc_Cut");
        SetSelection([]);
    }

    [RelayCommand]
    private async Task Paste()
    {
        FinishGesture();
        if (await Dialogs.PasteAsync() is not { } content || content is { Picture: null, Objects: null })
        {
            Say("Status_NothingToPaste");
            return;
        }

        if (content.Objects is { } objects)
        {
            PasteObjects(objects);
            return;
        }

        var picture = content.Picture!;
        var bytes = await RunBusyAsync(Loc["Busy_Working"], _ => EncodePng(picture));
        if (bytes is not null)
        {
            AddImage(bytes, picture.Width, picture.Height, Loc["VecObj_Image"]);
        }
    }

    private void PasteObjects(CopiedObjects objects)
    {
        if (TargetLayer() is not { } layer)
        {
            Say("Status_NoVectorLayer");
            return;
        }

        _timesPasted = ReferenceEquals(_lastPasted, objects) ? _timesPasted + 1 : 1;
        _lastPasted = objects;
        foreach (var (id, bytes) in objects.Images)
        {
            _document.Images.TryAdd(id, bytes);
        }

        var shift = Matrix2D.Translation(_timesPasted * PasteStep, _timesPasted * PasteStep);
        var pasted = objects.Nodes.Select(n => n.CloneNode()).ToList();
        var edit = new SceneEdit(_document, groups: [layer]);
        foreach (var node in pasted)
        {
            node.Transform *= shift * layer.WorldTransform.Invert();
            node.IsLocked = false;
            layer.Children.Add(node);
        }

        edit.Commit("Doc_Paste");
        SetSelection(pasted);
        StatusMessage = string.Empty;
    }

    private static IEnumerable<VectorShape> ShapesIn(IEnumerable<VectorNode> nodes) =>
        nodes.SelectMany(n => n is VectorGroup g ? g.Descendants() : [n]).OfType<VectorShape>();

    private static PixelBuffer Draw(VectorDocument document, IReadOnlyList<VectorNode> nodes)
    {
        var options = new VectorExportOptions(nodes, TransparentBackground: true);
        var area = VectorExport.Area(document, options);
        using var image = VectorExport.Rasterize(document, options with { Scale = Math.Min(1, MaxCopiedSide / Math.Max(1, Math.Max(area.Width, area.Height))) });
        var pixels = new PixelBuffer(image.Width, image.Height);
        using var pinned = new PinnedPixels(pixels);
        image.ReadPixels(pinned.Info, pinned.Address, pixels.Stride, 0, 0);
        return pixels;
    }

    private static byte[] EncodePng(PixelBuffer pixels)
    {
        using var pinned = new PinnedPixels(pixels);
        using var image = pinned.CreateImage();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
