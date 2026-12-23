using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

/// <summary>The layers panel: which layers and folders are chosen, and everything that can be done with them.</summary>
public sealed partial class RasterDocumentViewModel
{
    private readonly Dictionary<Guid, LayerRow> _rows = [];
    private IReadOnlyList<RasterItem> _selectedItems = [];
    private bool _syncingLayer;

    /// <summary>What the panel lists, top first, without what is in folded folders.</summary>
    public ObservableCollection<LayerRow> Rows { get; } = [];

    /// <summary>The rows are being put in order: what the list says of its selection meanwhile does not count.</summary>
    public bool IsArrangingRows { get; private set; }

    /// <summary>Raised when other layers or folders were chosen, or their rows moved.</summary>
    public event EventHandler? SelectedItemsChanged;

    /// <summary>What is chosen in the panel, the last one chosen at the end.</summary>
    public IReadOnlyList<RasterItem> SelectedItems => _selectedItems;

    /// <summary>The layer or folder that is chosen; null when there is none or several.</summary>
    public RasterItem? SelectedItem => _selectedItems is [var only] ? only : null;

    /// <summary>The same when it is a layer.</summary>
    public RasterLayer? SelectedLayer
    {
        get => SelectedItem as RasterLayer;
        set => Select(value is null ? [] : [value]);
    }

    public RasterFolder? SelectedFolder => SelectedItem as RasterFolder;

    public bool HasSelectedItem => _selectedItems.Count > 0;

    public bool HasSelectedLayer => SelectedLayer is not null;

    public bool HasSelectedFolder => SelectedFolder is not null;

    [ObservableProperty]
    public partial double SelectedOpacity { get; set; } = 100;

    [ObservableProperty]
    public partial Choice<BlendMode>? SelectedBlend { get; set; }

    [ObservableProperty]
    public partial string SelectedName { get; set; } = string.Empty;

    /// <summary>None of what is chosen is locked, so its opacity and blend mode can change.</summary>
    public bool CanChangeLook => HasSelectedItem && !IsSelectionLocked;

    /// <summary>The chosen items, without those that go with a folder that is chosen too.</summary>
    private IReadOnlyList<LayerNode> Chosen => _document.Tree.Outermost(_selectedItems);

    public void Select(params IReadOnlyList<RasterItem> items)
    {
        if (items.SequenceEqual(_selectedItems))
        {
            return;
        }

        foreach (var item in _selectedItems)
        {
            item.PropertyChanged -= OnSelectedItemPropertyChanged;
        }

        _selectedItems = [.. items];
        foreach (var item in _selectedItems)
        {
            item.PropertyChanged += OnSelectedItemPropertyChanged;
        }

        NotifySelection();
    }

    public void SelectRows(IReadOnlyList<LayerRow> rows) => Select([.. _selectedItems.Where(i => rows.Any(r => r.Item == i)), .. rows.Select(r => r.Item).Where(i => !_selectedItems.Contains(i))]);

    private void NotifySelection()
    {
        foreach (var name in (string[])[nameof(SelectedItems), nameof(SelectedItem), nameof(SelectedLayer), nameof(SelectedFolder), nameof(HasSelectedItem), nameof(HasSelectedLayer), nameof(HasSelectedFolder)])
        {
            OnPropertyChanged(name);
        }

        SyncSelectedItem();
        NotifyLayerCommands();
        FollowScope();
        SelectedItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What is being cropped or turned is another thing now.</summary>
    private void FollowScope()
    {
        if (!EditsWholeImage && !_working && !IsBusy)
        {
            StraightenAngle = 0;
        }

        if (ActiveTool == RasterToolKind.Crop)
        {
            Crop?.Reset();
        }
    }

    private void NotifyLayerCommands()
    {
        foreach (var command in (IRelayCommand[])[DeleteLayerCommand, DuplicateLayerCommand, MoveLayerUpCommand, MoveLayerDownCommand, MergeDownCommand,
            FlattenCommand, EditEffectsCommand, ResizeLayerCommand, GroupCommand, UngroupCommand])
        {
            command.NotifyCanExecuteChanged();
        }
    }

    private void OnSelectedItemPropertyChanged(object? sender, PropertyChangedEventArgs e) => SyncSelectedItem();

    private void SyncSelectedItem()
    {
        var item = _selectedItems.Count > 0 ? _selectedItems[^1] : null;
        _syncingLayer = true;
        SelectedOpacity = Math.Round((item?.Opacity ?? 1) * 100);
        SelectedBlend = BlendModes.FirstOrDefault(b => b.Value == (item?.BlendMode ?? BlendMode.Normal));
        SelectedName = SelectedItem?.Name ?? string.Empty;
        _syncingLayer = false;
        OnPropertyChanged(nameof(CanChangeLook));
        NotifyScope();
        SyncHidden();
    }

    /// <summary>Follows what was chosen to its new version. When it is gone, chooses what took its place.</summary>
    private void OnArranged()
    {
        var place = Rows.ToList().FindIndex(r => _selectedItems.Any(i => i.Id == r.Item.Id));
        var now = _document.Tree.All().ToDictionary(n => n.Item.Id, n => n.Item);
        List<RasterItem> kept = [.. _selectedItems.Select(i => now.GetValueOrDefault(i.Id)).OfType<RasterItem>()];
        ArrangeRows();
        if (kept.Count == 0 && _selectedItems.Count > 0 && Rows.Count > 0)
        {
            kept.Add(Rows[Math.Clamp(place, 0, Rows.Count - 1)].Item);
        }

        if (kept.SequenceEqual(_selectedItems))
        {
            NotifySelection();
        }
        else
        {
            Select(kept);
        }

        OnPropertyChanged(nameof(Layers));
        OnPropertyChanged(nameof(Summary));
        ScheduleThumbnails(null);
    }

    private void ArrangeRows()
    {
        List<LayerRow> rows = [.. List(_document.Tree, 0)];
        IsArrangingRows = true;
        for (var i = 0; i < rows.Count; i++)
        {
            var at = i < Rows.Count && Rows[i] == rows[i] ? i : Rows.IndexOf(rows[i]);
            if (at < 0)
            {
                Rows.Insert(i, rows[i]);
            }
            else if (at != i)
            {
                Rows.Move(at, i);
            }
        }

        while (Rows.Count > rows.Count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        IsArrangingRows = false;
        var known = _document.Tree.All().Select(n => n.Item.Id).ToHashSet();
        foreach (var gone in _rows.Keys.Where(id => !known.Contains(id)).ToList())
        {
            _rows.Remove(gone);
        }

        IEnumerable<LayerRow> List(IReadOnlyList<LayerNode> nodes, int depth)
        {
            foreach (var node in nodes.Reverse())
            {
                if (!_rows.TryGetValue(node.Item.Id, out var row))
                {
                    _rows[node.Item.Id] = row = new LayerRow(node.Item);
                }

                (row.Item, row.Depth) = (node.Item, depth);
                yield return row;
                if (row.IsExpanded)
                {
                    foreach (var child in List(node.Children, depth + 1))
                    {
                        yield return child;
                    }
                }
            }
        }
    }

    /// <summary>Something that acts on the pixels of a layer needs one that can be seen and changed; otherwise the status bar says why not.</summary>
    public RasterLayer? PaintableLayer()
    {
        if (SelectedFolder is not null)
        {
            Say("Status_ChooseLayerInFolder");
            return null;
        }

        return ChangeableItem() as RasterLayer;
    }

    /// <summary>The same for what a folder can also do.</summary>
    public RasterItem? ChangeableItem()
    {
        if (SelectedItem is not { } item)
        {
            Say(HasSelectedItem ? "Status_SeveralLayers" : "Status_NoLayer");
            return null;
        }

        return CanChange([item]) ? item : null;
    }

    /// <summary>None of the items is locked, and some can be seen; otherwise the status bar says why not.</summary>
    private bool CanChange(IReadOnlyList<RasterItem> items)
    {
        var tree = _document.Tree;
        if (IsLockedSomewhere(items))
        {
            return false;
        }

        if (items.Any(i => tree.IsShown(i)))
        {
            StatusMessage = string.Empty;
            return true;
        }

        Say(items[0].IsVisible ? "Status_FolderHidden" : items[0] is RasterFolder ? "Status_ThisFolderHidden" : "Status_LayerHidden");
        return false;
    }

    private bool IsLockedSomewhere(IReadOnlyList<RasterItem> items)
    {
        if (items.Select(_document.Tree.LockOn).FirstOrDefault(l => l is not null) is not { } locked)
        {
            return false;
        }

        StatusMessage = items is [RasterLayer only] && only == locked ? Loc["Status_LayerLocked"] : Loc.Format("Status_LockedInside", locked.Name);
        return true;
    }

    /// <summary>A locked folder keeps what it has: nothing goes in or out of it.</summary>
    private bool IsFolderLocked(IEnumerable<RasterItem> items, RasterFolder? into = null)
    {
        var folder = into is { IsLocked: true } ? into : items.SelectMany(_document.Tree.FoldersOf).FirstOrDefault(f => f.IsLocked);
        if (folder is not null)
        {
            StatusMessage = Loc.Format("Status_LockedInside", folder.Name);
        }

        return folder is not null;
    }

    partial void OnSelectedOpacityChanged(double value) =>
        SetLook(nameof(RasterItem.Opacity), i => i.Opacity, (i, v) => i.Opacity = v, Math.Clamp(value / 100, 0, 1), "Doc_LayerOpacity");

    partial void OnSelectedBlendChanged(Choice<BlendMode>? value)
    {
        if (value is not null)
        {
            SetLook(nameof(RasterItem.BlendMode), i => i.BlendMode, (i, v) => i.BlendMode = v, value.Value, "Doc_LayerBlend");
        }
    }

    private void SetLook<T>(string property, Func<RasterItem, T> get, Action<RasterItem, T> set, T value, string description)
    {
        if (_syncingLayer || !CanEdit || _selectedItems.All(i => EqualityComparer<T>.Default.Equals(get(i), value)))
        {
            return;
        }

        if (IsLockedSomewhere(_selectedItems))
        {
            var why = StatusMessage;
            SyncSelectedItem();
            StatusMessage = why;
            return;
        }

        Execute(new SetItemsCommand<T>(_selectedItems, property, get, set, value, description));
    }

    partial void OnSelectedNameChanged(string value)
    {
        if (!_syncingLayer && CanEdit && SelectedItem is { } item && !string.IsNullOrWhiteSpace(value) && item.Name != value)
        {
            Execute(new SetPropertyCommand<string>(item, nameof(RasterItem.Name), v => item.Name = v, item.Name, value, "Doc_LayerRename"));
        }
    }

    [RelayCommand]
    private void ToggleVisible(LayerRow row) =>
        Toggle(row, nameof(RasterItem.IsVisible), i => i.IsVisible, (i, v) => i.IsVisible = v, "Doc_LayerVisibility");

    [RelayCommand]
    private void ToggleLocked(LayerRow row) =>
        Toggle(row, nameof(RasterItem.IsLocked), i => i.IsLocked, (i, v) => i.IsLocked = v, "Doc_LayerLock");

    /// <summary>On one of several chosen rows, it is for all of them.</summary>
    private void Toggle(LayerRow row, string property, Func<RasterItem, bool> get, Action<RasterItem, bool> set, string description)
    {
        if (CanEdit)
        {
            _document.History.EndMerge();
            Execute(new SetItemsCommand<bool>(_selectedItems.Contains(row.Item) ? _selectedItems : [row.Item], property, get, set, !get(row.Item), description));
            _document.History.EndMerge();
        }
    }

    [RelayCommand]
    private void ToggleExpanded(LayerRow row)
    {
        if (row.Item is RasterFolder folder)
        {
            Fold(folder, !folder.IsCollapsed);
        }
    }

    private void Fold(RasterFolder folder, bool isCollapsed)
    {
        folder.IsCollapsed = isCollapsed;
        if (isCollapsed && _selectedItems.Any(i => _document.Tree.FoldersOf(i).Contains(folder)))
        {
            Select(folder);
        }

        ArrangeRows();
        _rows[folder.Id].ExpandedChanged();
        SelectedItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Rearrange(IReadOnlyList<LayerNode> tree, string description) =>
        Execute(new ReplaceLayersCommand(_document, tree, _document.Width, _document.Height, description));

    [RelayCommand]
    private void AddLayer()
    {
        if (CanEdit)
        {
            InsertAboveSelected(new RasterLayer(NewLayerName(), PixelBuffer.Empty(_document.Width, _document.Height)), "Doc_AddLayer", select: true);
        }
    }

    [RelayCommand]
    private void AddFolder()
    {
        if (CanEdit)
        {
            InsertAboveSelected(new RasterFolder(NewName("Doc_FolderN")), "Doc_AddFolder", select: true);
        }
    }

    private string NewLayerName() => NewName("Doc_LayerN", Layers.Count);

    private string NewName(string key, int after = 0)
    {
        var used = _document.Tree.All().Select(n => n.Item.Name).ToHashSet();
        return Enumerable.Range(after + 1, used.Count + 1).Select(n => Loc.Format(key, n)).First(name => !used.Contains(name));
    }

    /// <summary>In front of what is chosen, or in the folder that is chosen, unless it would end in a locked folder.</summary>
    private void InsertAboveSelected(RasterItem item, string description, bool select)
    {
        var tree = _document.Tree;
        var target = _selectedItems.Count > 0 ? _selectedItems[^1] : null;
        var place = target is RasterFolder ? DropPlace.Inside : DropPlace.Above;
        if (target is not null && tree.FoldersOf(target).Append(target).OfType<RasterFolder>().FirstOrDefault(f => f.IsLocked) is { } locked)
        {
            (target, place) = (locked, DropPlace.Above);
        }

        if (place == DropPlace.Inside && target is RasterFolder folder)
        {
            folder.IsCollapsed = false;
        }

        Rearrange(tree.Insert([new LayerNode(item)], target, place), description);
        if (select)
        {
            Select(item);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedItem))]
    private void DuplicateLayer()
    {
        if (!CanEdit || IsFolderLocked(_selectedItems))
        {
            return;
        }

        var tree = _document.Tree;
        var copies = new List<RasterItem>();
        foreach (var node in Chosen)
        {
            var copy = Copy(node, Loc.Format("Doc_LayerCopy", node.Item.Name));
            tree = tree.InsertAbove(node.Item, copy);
            copies.Add(copy.Item);
        }

        Rearrange(tree, "Doc_DuplicateLayer");
        Select(copies);
    }

    private static LayerNode Copy(LayerNode node, string name)
    {
        RasterItem copy = node.Item is RasterLayer layer ? layer.Another(name, layer.Pixels.Clone(), layer.Outside, layer.Mask?.Clone()) : ((RasterFolder)node.Item).Another(name);
        LayerTransform.Follow(node.Item, copy, Matrix2D.Identity);
        return new LayerNode(copy, [.. node.Children.Select(c => Copy(c, c.Item.Name))]);
    }

    /// <summary>An image has at least one layer.</summary>
    private bool CanDeleteLayer() => HasSelectedItem && _document.Tree.Without(_selectedItems).Layers().Any();

    [RelayCommand(CanExecute = nameof(CanDeleteLayer))]
    private void DeleteLayer()
    {
        if (CanEdit && !IsLockedSomewhere(_selectedItems))
        {
            Rearrange(_document.Tree.Without(_selectedItems), "Doc_DeleteLayer");
        }
    }

    private bool CanMoveUp() => Next(+1) is not null;

    private bool CanMoveDown() => Next(-1) is not null;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveLayerUp() => MoveSelected(+1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveLayerDown() => MoveSelected(-1);

    /// <summary>What the chosen items would pass over: the next one at their level or, at the end of a folder, the folder.</summary>
    private RasterItem? Next(int direction)
    {
        if (Chosen is not { Count: > 0 } chosen)
        {
            return null;
        }

        var edge = (direction > 0 ? chosen[^1] : chosen[0]).Item;
        var siblings = _document.Tree.SiblingsOf(edge).Select(n => n.Item).ToList();
        var next = siblings.IndexOf(edge) + direction;
        return next >= 0 && next < siblings.Count ? siblings[next] : _document.Tree.FoldersOf(edge) is [.., var folder] ? folder : null;
    }

    private void MoveSelected(int direction)
    {
        if (Next(direction) is { } next)
        {
            DropItems(_selectedItems, next, direction > 0 ? DropPlace.Above : DropPlace.Below);
        }
    }

    public bool CanDrop(IReadOnlyList<RasterItem> items, RasterItem target, DropPlace place) => _document.Tree.Move(items, target, place) is not null;

    /// <summary>Takes items to another place of the panel; false when they cannot go there.</summary>
    public bool DropItems(IReadOnlyList<RasterItem> items, RasterItem target, DropPlace place)
    {
        if (!CanEdit || _document.Tree.Move(items, target, place) is not { } moved
            || IsFolderLocked([.. items, target], place == DropPlace.Inside ? target as RasterFolder : null))
        {
            return false;
        }

        Rearrange(moved, "Doc_MoveLayer");
        return true;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedItem))]
    private void Group()
    {
        if (CanEdit && !IsFolderLocked(_selectedItems))
        {
            var folder = new RasterFolder(NewName("Doc_FolderN"));
            Rearrange(_document.Tree.Group(_selectedItems, folder), "Doc_Group");
            Select(folder);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedFolder))]
    private void Ungroup()
    {
        if (!CanEdit || SelectedFolder is not { } folder || IsFolderLocked([folder], folder))
        {
            return;
        }

        List<RasterItem> inside = [.. _document.Tree.Find(folder)!.Children.Select(n => n.Item)];
        var changesLook = inside.Count > 0 && !(new FolderState(folder, []).IsOpen && folder.IsVisible);
        Rearrange(_document.Tree.Ungroup(folder), "Doc_Ungroup");
        Select(inside.Count > 0 ? inside : [.. _selectedItems]);
        if (changesLook)
        {
            Say("Status_UngroupLook");
        }
    }

    private RasterLayer? LayerBelow()
    {
        if (SelectedLayer is not { } upper)
        {
            return null;
        }

        var siblings = _document.Tree.SiblingsOf(upper).Select(n => n.Item).ToList();
        return siblings.IndexOf(upper) is > 0 and var index ? siblings[index - 1] as RasterLayer : null;
    }

    private bool CanMergeDown() => LayerBelow() is not null;

    [RelayCommand(CanExecute = nameof(CanMergeDown))]
    private async Task MergeDown()
    {
        if (!CanEdit || SelectedLayer is not { } upper || LayerBelow() is not { } lower)
        {
            return;
        }

        if (upper.IsLocked || lower.IsLocked)
        {
            Say("Status_MergeLocked");
            return;
        }

        if (IsFolderLocked([upper]))
        {
            return;
        }

        if (!upper.IsVisible || !lower.IsVisible)
        {
            Say("Status_MergeHidden");
            return;
        }

        if (await RunBusyAsync(Loc["Busy_Working"], _ => Compositor.MergeDown(upper, lower)) is { } merged)
        {
            Rearrange(_document.Tree.Without([upper]).Replace(lower, merged), "Doc_MergeDown");
            Select(merged);
        }
    }

    private bool CanFlatten() => _document.Tree.All().Skip(1).Any();

    [RelayCommand(CanExecute = nameof(CanFlatten))]
    private async Task Flatten()
    {
        if (!CanEdit || !await CanChangeWholeAsync())
        {
            return;
        }

        var states = LayerState.Of(_document.Tree);
        var name = Layers is [var lowest, ..] ? lowest.Name : NewLayerName();
        var hidden = _document.Tree.All().Any(n => !n.Item.IsVisible);
        var flat = await RunBusyAsync(Loc["Busy_Working"], _ => new RasterLayer(name, Compositor.Flatten(states, _document.Width, _document.Height)));
        if (flat is null)
        {
            return;
        }

        Rearrange([new LayerNode(flat)], "Doc_Flatten");
        Select(flat);
        if (hidden)
        {
            Say("Status_FlattenHidden");
        }
    }
}
