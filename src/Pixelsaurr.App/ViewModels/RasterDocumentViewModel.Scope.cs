using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>What cropping, turning, resizing and adjusting act on: what is chosen in the panel, or the whole image (docs/DECISIONS.md D-062).</summary>
public sealed partial class RasterDocumentViewModel
{
    /// <summary>What the user chose; until then, the layer when there are several.</summary>
    private bool? _wantsWholeImage;
    private readonly Dictionary<Guid, (LayerBox? Box, long Pixels, long Mask, bool IsMaskOn, object Outside)> _boxes = [];

    /// <summary>With only one layer both are the same.</summary>
    public bool HasScope => _document.Tree.All().Skip(1).Any();

    public bool EditsWholeImage => !HasScope || (_wantsWholeImage ?? false);

    /// <summary>For the selector: 0 is what is chosen, 1 the whole image.</summary>
    public int ScopeIndex
    {
        get => EditsWholeImage ? 1 : 0;
        set
        {
            if (value < 0 || value == ScopeIndex)
            {
                return;
            }

            Tool.Interrupt();
            StraightenAngle = 0;
            _wantsWholeImage = value == 1;
            StatusMessage = string.Empty;
            NotifyScope();
            Crop?.Reset();
        }
    }

    public string ScopeLabel => Loc[_selectedItems.Count > 1 ? "Scope_Layers" : SelectedFolder is not null ? "Scope_Folder" : "Scope_Layer"];

    /// <summary>The row of the panel of what is being edited; null when there is none or several.</summary>
    public LayerRow? SelectedRow => SelectedItem is { } item ? _rows.GetValueOrDefault(item.Id) : null;

    public bool IsLayerRow => SelectedRow is { IsFolder: false };

    public bool IsFolderRow => SelectedRow is { IsFolder: true };

    public string SelectedCount => _selectedItems.Count == 0 ? Loc["Doc_NothingChosen"] : Loc.Format("Doc_SeveralChosen", _selectedItems.Count);

    /// <summary>What keeps what is chosen from being changed.</summary>
    public bool IsSelectionLocked => _selectedItems.Any(i => _document.Tree.LockOn(i) is not null);

    private void NotifyScope()
    {
        foreach (var name in (string[])[nameof(HasScope), nameof(EditsWholeImage), nameof(ScopeIndex), nameof(ScopeLabel), nameof(SelectedRow), nameof(IsLayerRow),
            nameof(IsFolderRow), nameof(SelectedCount), nameof(IsSelectionLocked), nameof(NextStep)])
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>What is chosen, when it can be changed; otherwise the status bar says why not.</summary>
    public IReadOnlyList<RasterItem> ChangeableItems()
    {
        if (!HasSelectedItem)
        {
            Say("Status_NoLayer");
            return [];
        }

        return CanChange(_selectedItems) ? _selectedItems : [];
    }

    /// <summary>Before changing the whole image: asks when something is locked.</summary>
    private async Task<bool> CanChangeWholeAsync(IEnumerable<RasterItem>? items = null)
    {
        var tree = _document.Tree;
        List<string> locked = [.. (items ?? tree.All().Select(n => n.Item)).Select(i => i.IsLocked ? i : tree.FoldersOf(i).FirstOrDefault(f => f.IsLocked))
            .OfType<RasterItem>().Distinct().Select(i => $"“{i.Name}”")];
        return locked.Count == 0
            || await Dialogs.ConfirmAsync(Loc["Locked_Title"], Loc.Format("Locked_Message", string.Join(", ", locked)), Loc["Locked_Change"], Loc["Tip_LockedChange"]);
    }

    /// <summary>What a layer shows, wherever it is; null when it shows nothing.</summary>
    public LayerBox? BoxOf(RasterLayer layer)
    {
        var state = (layer.Pixels.Version, layer.Mask?.Version ?? 0, layer.IsMaskOn, (object)layer.Outside);
        if (_boxes.TryGetValue(layer.Id, out var known) && (known.Pixels, known.Mask, known.IsMaskOn, known.Outside) == state)
        {
            return known.Box;
        }

        var box = LayerTransform.BoxOf(layer);
        _boxes[layer.Id] = (box, state.Item1, state.Item2, state.IsMaskOn, state.Item4);
        return box;
    }

    /// <summary>Around several layers, or what is in a folder, always upright; one layer alone can have it turned.</summary>
    public LayerBox? BoxOf(IReadOnlyList<RasterItem> items)
    {
        if (items is [RasterLayer only])
        {
            return BoxOf(only);
        }

        var tree = _document.Tree;
        var bounds = Rect2.UnionAll(tree.Outermost(items).Layers().Where(l => tree.IsShown(l)).Select(BoxOf).OfType<LayerBox>().Select(b => b.Bounds));
        return bounds is { } rect ? new LayerBox(rect, Matrix2D.Identity) : null;
    }

    /// <summary>The layer on top at a point, and what is near enough for thin letters to be easy to hit; null when there is none.</summary>
    public RasterLayer? LayerAt(double x, double y, bool alsoLocked)
    {
        const double Near = 4;
        var reach = Near / Viewport.Zoom;
        var tree = _document.Tree;
        return tree.Layers().Reverse().Where(l => l.Opacity > 0 && tree.IsShown(l) && (alsoLocked || tree.LockOn(l) is null))
            .FirstOrDefault(l => Shows(l, x, y) || new (double X, double Y)[] { (-reach, 0), (reach, 0), (0, -reach), (0, reach) }.Any(d => Shows(l, x + d.X, y + d.Y)));
    }

    private bool Shows(RasterLayer layer, double x, double y)
    {
        const int Seen = 16;
        var (px, py) = ((int)Math.Floor(x), (int)Math.Floor(y));
        static bool Has(PixelBuffer pixels, LayerMask? mask, int x, int y) => x >= 0 && y >= 0 && x < pixels.Width && y < pixels.Height
            && pixels.Pixels[(y * pixels.Stride) + (x * 4) + 3] * (mask?.Coverage[(y * pixels.Width) + x] ?? 255) >= Seen * 255;
        if (!Has(layer.Pixels, layer.IsMaskOn ? layer.Mask : null, px, py)
            && !layer.Outside.Any(p => Has(p.Pixels, layer.IsMaskOn ? p.Mask : null, px - p.X, py - p.Y)))
        {
            return false;
        }

        return !_document.Grid.Bounds.Contains(px, py)
            || _document.Tree.FoldersOf(layer).All(f => !f.IsMaskOn || f.Mask is not { } mask || mask.Coverage[(py * mask.Width) + px] >= Seen);
    }

    /// <summary>What crop starts from: the canvas, or what is seen of what is chosen.</summary>
    public PixelRect CropArea()
    {
        var canvas = _document.Grid.Bounds;
        if (EditsWholeImage)
        {
            return canvas;
        }

        return BoxOf(_selectedItems) is { Bounds: var b } ? PixelRect.Enclosing(b.Left, b.Top, b.Right, b.Bottom).Intersect(canvas) : PixelRect.Empty;
    }

    /// <summary>Whether a change to what is chosen, or to the whole image, makes sense now; otherwise the status bar says why not.</summary>
    public bool CanChangeScope()
    {
        if (EditsWholeImage)
        {
            return true;
        }

        if (ChangeableItems() is not { Count: > 0 } items)
        {
            return false;
        }

        if (BoxOf(items) is null)
        {
            Say("Status_LayerEmpty");
            return false;
        }

        return true;
    }

    /// <summary>Moves, scales or turns layers and folders with everything inside, as one undo step.</summary>
    /// <param name="shows">Say that something is being done: not for what the user is dragging, which is seen anyway.</param>
    public async Task<bool> TransformItemsAsync(IReadOnlyList<RasterItem> items, Matrix2D change, string description, bool isSmooth = true, bool shows = true)
    {
        var nodes = _document.Tree.Outermost(items).All().Select(n => n.Item).ToList();
        if (change.IsIdentity || !CanEdit || nodes.Count == 0)
        {
            return false;
        }

        Dictionary<RasterItem, RasterItem> Transform(CancellationToken token) => nodes.ToDictionary(i => i, i => i is RasterFolder folder
            ? (RasterItem)LayerTransform.Apply(folder, change, isSmooth, token)
            : LayerTransform.Apply((RasterLayer)i, change, isSmooth, token));

        Dictionary<RasterItem, RasterItem>? changed;
        if (shows)
        {
            changed = await RunBusyAsync(Loc["Busy_Working"], Transform);
        }
        else
        {
            _working = true;
            try
            {
                changed = await Task.Run(() => Transform(CancellationToken.None));
            }
            finally
            {
                _working = false;
            }
        }

        if (changed is null)
        {
            return false;
        }

        Rearrange(_document.Tree.Replace(i => changed.GetValueOrDefault(i, i)), description);
        return true;
    }

    /// <summary>Turns or mirrors what is chosen around its centre. Whole pixels go to whole pixels, and four quarter turns come back.</summary>
    private async Task TurnItemsAsync(string description, int quarters, bool flipsX = false, bool flipsY = false)
    {
        if (!CanEdit || !CanChangeScope())
        {
            return;
        }

        var items = _selectedItems;
        var box = BoxOf(items)!.Value.Bounds;
        await TransformItemsAsync(items, QuarterTurn(box, quarters, flipsX, flipsY), description);
    }

    private static Matrix2D QuarterTurn(Rect2 box, int quarters, bool flipsX, bool flipsY)
    {
        var turn = quarters switch
        {
            1 => new Matrix2D(0, 1, -1, 0, 0, 0),
            -1 => new Matrix2D(0, -1, 1, 0, 0, 0),
            2 => Matrix2D.Scale(-1, -1),
            _ => Matrix2D.Scale(flipsX ? -1 : 1, flipsY ? -1 : 1),
        };
        var center = box.Center;
        var isTurned = Math.Abs(quarters) == 1;
        var after = turn.TransformBounds(box);
        var isWhole = new[] { box.X, box.Y, box.Width, box.Height }.All(v => v == Math.Round(v));
        var (x, y) = isTurned && isWhole
            ? (box.X + Math.Truncate((box.Width - box.Height) / 2), box.Y + Math.Truncate((box.Height - box.Width) / 2))
            : (center.X - (after.Width / 2), center.Y - (after.Height / 2));
        return turn * Matrix2D.Translation(x - after.X, y - after.Y);
    }

    /// <summary>How a few degrees change what is chosen. One that covers the canvas grows a little, so that no corner is left empty.</summary>
    private Matrix2D? TiltOf(IReadOnlyList<RasterItem> items, double angle)
    {
        if (BoxOf(items) is not { } box)
        {
            return null;
        }

        var canvas = new Rect2(0, 0, _document.Width, _document.Height);
        if (box.Rect != canvas && !(LayerTransform.IsUpright(box.Place) && box.Bounds.Contains(canvas)))
        {
            return Matrix2D.Rotation(angle, box.Center);
        }

        var grows = _document.Width / Straightening.Frame(_document.Width, _document.Height, angle).Width;
        return Matrix2D.Scale(grows, grows, canvas.Center) * Matrix2D.Rotation(angle, canvas.Center);
    }

    /// <summary>Shows what is chosen turned, or not at all when the whole image is being turned instead.</summary>
    private void PreviewTilt(double angle)
    {
        Display.PreviewAngle = EditsWholeImage ? angle : 0;
        var matrix = EditsWholeImage || angle == 0 ? null : TiltOf(_selectedItems, angle);
        Display.SetPreview(matrix is null ? [] : _selectedItems, matrix is { } m ? LayerTransform.ToSkia(m) : SKMatrix.Identity);
    }

    /// <summary>Leaves only what is inside <paramref name="rect"/> of what is chosen. The rest is hidden, so it can come back.</summary>
    private void CropItems(PixelRect rect)
    {
        if (!CanEdit || !CanChangeScope())
        {
            return;
        }

        const string Description = "Doc_CropLayer";
        var (width, height) = (_document.Width, _document.Height);
        var steps = new List<IUndoableCommand>();
        foreach (var item in _document.Tree.Outermost(_selectedItems).Select(n => n.Item))
        {
            steps.Add(new SetMaskCommand(item, LayerMask.Keeping(item.Mask, width, height, rect, item is RasterFolder ? (byte)0 : (byte)255), Description));
            if (item is RasterLayer { Outside.Count: > 0 } layer)
            {
                steps.Add(new SetOutsideCommand(layer, layer.Outside, [.. layer.Outside.Select(p => p with { Mask = LayerMask.Filled(p.Pixels.Width, p.Pixels.Height, 0) })], Description));
            }

            if (!item.IsMaskOn)
            {
                steps.Add(SwitchMask(item, true));
            }
        }

        Execute(new CompositeCommand(Description, steps));
        Crop?.Reset();
        Say("Status_LayerCropped");
    }

    /// <summary>The layers that an adjustment changes: those that are seen and have something.</summary>
    private async Task<IReadOnlyList<RasterLayer>> LayersToAdjustAsync()
    {
        var tree = _document.Tree;
        if (!EditsWholeImage && ChangeableItems() is not { Count: > 0 })
        {
            return [];
        }

        List<RasterLayer> layers = [.. (EditsWholeImage ? tree : tree.Outermost(_selectedItems)).Layers().Where(l => tree.IsShown(l) && !(IsEmpty(l) && l.Outside.Count == 0))];
        if (layers.Count == 0)
        {
            Say(HasScope ? "Status_ChooseFull" : "Status_LayerEmpty");
            return [];
        }

        return !EditsWholeImage || await CanChangeWholeAsync(layers) ? layers : [];
    }
}
