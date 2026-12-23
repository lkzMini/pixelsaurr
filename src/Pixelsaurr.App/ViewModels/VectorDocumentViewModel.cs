using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;

namespace Pixelsaurr.App.ViewModels;

public sealed record VectorToolChoice(VectorToolKind Kind, string Tooltip, Key Shortcut)
{
    /// <summary>What the tool does and how to use it.</summary>
    public string Help => Services.Localizer.Instance["VecToolHelp_" + Kind];

    public string Description => Tooltip + "\n" + Help;
}

/// <summary>Illustration editor: scene tree, selection, tools, properties and arrange commands.</summary>
public sealed partial class VectorDocumentViewModel : DocumentViewModel, ICanvasInputHandler, ICanvasDocument
{
    /// <summary>Click tolerance in screen pixels; divided by the zoom, so it is the same on screen at any zoom.</summary>
    public const double HitTolerancePixels = 4;

    private readonly VectorDocument _document;
    private readonly Dictionary<VectorToolKind, VectorTool> _tools = [];
    private readonly Dictionary<VectorNode, VectorNodeItem> _items = [];
    private List<VectorNode> _selection = [];
    private int _created;

    public VectorDocumentViewModel(VectorDocument document, string embeddedMediaDirectory, IDialogService dialogs)
        : base(document, embeddedMediaDirectory, dialogs)
    {
        _document = document;
        Display = new VectorDisplay(document) { GridSize = GridSize };
        Display.Viewport.Changed += (_, _) => OnPropertyChanged(nameof(ZoomText));
        document.SceneChanged += (_, _) => OnSceneChanged();
        Tools =
        [
            new(VectorToolKind.Select, Loc["VecTool_Select"] + " (V)", Key.V),
            new(VectorToolKind.DirectSelect, Loc["VecTool_DirectSelect"] + " (A)", Key.A),
            new(VectorToolKind.Pen, Loc["VecTool_Pen"] + " (P)", Key.P),
            new(VectorToolKind.Pencil, Loc["VecTool_Pencil"] + " (N)", Key.N),
            new(VectorToolKind.Text, Loc["VecTool_Text"] + " (T)", Key.T),
            new(VectorToolKind.Rectangle, Loc["VecTool_Rectangle"] + " (M)", Key.M),
            new(VectorToolKind.Ellipse, Loc["VecTool_Ellipse"] + " (L)", Key.L),
            new(VectorToolKind.Line, Loc["VecTool_Line"] + " (U)", Key.U),
            new(VectorToolKind.Polygon, Loc["VecTool_Polygon"] + " (Y)", Key.Y),
        ];
        SelectedTool = Tools[0];
        ActiveLayer = document.Layers.OfType<VectorGroup>().LastOrDefault();
        _created = HighestNumber(document);
        SyncTree();
        RefreshProperties();
        InitializeHints();
    }

    public VectorDocument VectorDocument => _document;

    public VectorDisplay Display { get; }

    public override string KindLabel => Loc["Doc_KindVector"];

    public override string Summary => Loc.Format("Doc_ArtboardFormat", PresetLabel(_document.Artboard), _document.Artboard.Width, _document.Artboard.Height);

    public static string PresetLabel(Artboard artboard) =>
        Artboard.Presets.Any(p => p.Preset == artboard.Preset) ? Loc["Preset_" + artboard.Preset] : Loc["New_Custom"];

    public string ZoomText => $"{Display.Viewport.Zoom * 100:0.#} %";

    [ObservableProperty]
    public partial string CursorText { get; set; } = string.Empty;

    public IReadOnlyList<VectorToolChoice> Tools { get; }

    [ObservableProperty]
    public partial VectorToolChoice? SelectedTool { get; set; }

    public VectorToolKind ActiveTool => SelectedTool?.Kind ?? VectorToolKind.Select;

    public VectorTool Tool => ToolFor(ActiveTool);

    public ObservableCollection<VectorNodeItem> Tree { get; } = [];

    /// <summary>
    /// The tree rows that are showing (every ancestor expanded), in order, for the panel's virtualized list: a
    /// non-virtualized tree view built the controls of every row, ~170 KB each, 350 MB with 2000 objects.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<VectorNodeItem> Rows { get; private set; } = [];

    /// <summary>Layer that receives new objects.</summary>
    [ObservableProperty]
    public partial VectorGroup? ActiveLayer { get; set; }

    public IReadOnlyList<VectorNode> Selection => _selection;

    public bool HasSelection => _selection.Count > 0;

    /// <summary>Raised when the selection changes (the tree view mirrors it).</summary>
    public event EventHandler? SelectionChanged;

    [ObservableProperty]
    public partial bool SnapToGrid { get; set; }

    [ObservableProperty]
    public partial bool SnapToObjects { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowGrid { get; set; }

    [ObservableProperty]
    public partial double GridSize { get; set; } = 10;

    private VectorTool ToolFor(VectorToolKind kind)
    {
        if (!_tools.TryGetValue(kind, out var tool))
        {
            tool = kind switch
            {
                VectorToolKind.Select => new SelectTool(this),
                VectorToolKind.DirectSelect => new DirectSelectTool(this),
                VectorToolKind.Pen => new PenTool(this),
                VectorToolKind.Pencil => new PencilTool(this),
                VectorToolKind.Text => new VectorTextTool(this),
                _ => new VectorShapeTool(this, kind),
            };
            _tools[kind] = tool;
        }

        return tool;
    }

    partial void OnSelectedToolChanged(VectorToolChoice? oldValue, VectorToolChoice? newValue)
    {
        if (oldValue is not null)
        {
            ToolFor(oldValue.Kind).Deactivate();
        }

        OnPropertyChanged(nameof(ActiveTool));
        OnPropertyChanged(nameof(ShowShapeOptions));
        OnPropertyChanged(nameof(ShowPencilOptions));
        OnPropertyChanged(nameof(ShowNodeOptions));
        RedrawOverlay();
    }

    partial void OnShowGridChanged(bool value)
    {
        Display.ShowGrid = value;
        Display.RequestRedraw();
    }

    partial void OnGridSizeChanged(double value)
    {
        Display.GridSize = Math.Max(1, value);
        Display.RequestRedraw();
    }

    public void RedrawOverlay() => Display.RequestRedraw();

    // ---- Selection -------------------------------------------------------------------------------------------

    public void SetSelection(IEnumerable<VectorNode> nodes)
    {
        var next = SceneOperations.InDrawOrder(_document, nodes);
        if (next.SequenceEqual(_selection))
        {
            return;
        }

        _selection = next;
        if (_selection.Count > 0 && LayerOf(_selection[^1]) is { } layer)
        {
            ActiveLayer = layer;
        }

        OnSelectionChanged();
    }

    public void ToggleSelected(VectorNode node) =>
        SetSelection(_selection.Contains(node) ? _selection.Where(n => n != node) : _selection.Append(node));

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(HasSelection));
        if (_tools.GetValueOrDefault(VectorToolKind.DirectSelect) is DirectSelectTool direct)
        {
            direct.ClearNodes();
        }

        foreach (var command in new IRelayCommand[] { DeselectCommand, ClearSelectionCommand, DuplicateCommand, GroupCommand, UngroupCommand,
            BringForwardCommand, SendBackwardCommand, BringToFrontCommand, SendToBackCommand, AlignCommand, DistributeCommand,
            CombineCommand, ConvertToPathCommand, CutCommand, CopyCommand })
        {
            command.NotifyCanExecuteChanged();
        }

        RefreshProperties();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        RedrawOverlay();
    }

    public VectorGroup? LayerOf(VectorNode node) =>
        node.Parent == _document.Root ? node as VectorGroup : node.Ancestors().OfType<VectorGroup>().FirstOrDefault(a => a.Parent == _document.Root);

    /// <summary>What a click on a shape selects: its outermost group below the layer (or the shape itself).</summary>
    public VectorNode SelectableFor(VectorNode node)
    {
        var current = node;
        while (current.Parent is { } parent && parent != _document.Root && parent.Parent != _document.Root)
        {
            current = parent;
        }

        return current;
    }

    public VectorNode? HitSelectable(Point2 point) =>
        SceneQuery.HitTest(_document, point, HitTolerancePixels / Display.Viewport.Zoom) is { } shape ? SelectableFor(shape) : null;

    /// <summary>Frame around the selection: the object's own box for one object, the overall bounds for several.</summary>
    public SelectionFrame? Frame()
    {
        var nodes = SceneOperations.Topmost(_selection);
        if (nodes.Count == 1)
        {
            var node = nodes[0];
            Rect2? local = node switch
            {
                VectorShape shape => GeometryBuilder.LocalBounds(shape.Geometry),
                VectorGroup group => Rect2.UnionAll(group.Children.Where(c => c.IsVisible).Select(c => SceneQuery.Bounds(c, Matrix2D.Identity)).OfType<Rect2>()),
                _ => null,
            };
            return local is { } l ? new SelectionFrame(node.WorldTransform, l) : null;
        }

        return SceneQuery.SelectionBounds(nodes) is { } bounds ? new SelectionFrame(Matrix2D.Identity, bounds) : null;
    }

    public SnapOptions SnapOptions() => new(SnapToGrid, GridSize, SnapToObjects, 6 / Display.Viewport.Zoom);

    /// <summary>Boxes that moving objects snap to: the other visible objects and the artboard.</summary>
    public List<Rect2> SnapTargets(IReadOnlyCollection<VectorNode> moving)
    {
        var targets = new List<Rect2> { new(0, 0, _document.Artboard.Width, _document.Artboard.Height) };
        if (!SnapToObjects)
        {
            return targets;
        }

        var excluded = moving.ToHashSet();
        foreach (var layer in _document.Layers.Where(l => l.IsVisible).OfType<VectorGroup>())
        {
            foreach (var child in layer.Children.Where(c => c.IsVisible && !excluded.Contains(c)))
            {
                if (SceneQuery.WorldBounds(child) is { } bounds)
                {
                    targets.Add(bounds);
                }
            }
        }

        return targets;
    }

    public (Point2 Point, IReadOnlyList<SnapGuide> Guides) Snap(Point2 point) =>
        SnapToGrid || SnapToObjects ? Snapping.SnapPoint(point, SnapTargets([]), SnapOptions()) : (point, []);

    // ---- Creating objects ------------------------------------------------------------------------------------

    public string NewName(VectorToolKind kind) => $"{Loc["VecObj_" + kind]} {_created + 1}";

    /// <summary>Localized, numbered names for imported SVG objects that have no id ("Rectangle 3").</summary>
    public static Func<string, string> ImportedNames()
    {
        var counts = new Dictionary<string, int>();
        return kind =>
        {
            var key = kind == "Path" ? "Pen" : kind;
            counts[key] = counts.GetValueOrDefault(key) + 1;
            return $"{Localizer.Instance["VecObj_" + key]} {counts[key]}";
        };
    }

    public void AddShape(VectorNode node)
    {
        if (TargetLayer() is not { } layer)
        {
            StatusMessage = Loc["Status_NoVectorLayer"];
            return;
        }

        _created++;
        SceneOperations.Add(_document, layer, node, "Vec_Add");
        SetSelection([node]);
        StatusMessage = string.Empty;
    }

    /// <summary>Where the numbering of new objects goes on in a drawing that already has some.</summary>
    private static int HighestNumber(VectorDocument document) => document.AllNodes()
        .Select(n => n.Name[(n.Name.LastIndexOf(' ') + 1)..])
        .Select(end => end.Length <= 5 && int.TryParse(end, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : 0)
        .DefaultIfEmpty(0).Max();

    /// <summary>Tells the user something about what they just did.</summary>
    public void Say(string key) => StatusMessage = Loc[key];

    public override void FinishGesture() => Tool.Finish();

    /// <summary>In the middle of an interaction, takes that back; the history is left alone.</summary>
    public override void Undo()
    {
        if (Tool.IsWorking)
        {
            Tool.StepBack();
            return;
        }

        base.Undo();
    }

    public override void Redo()
    {
        if (!Tool.IsWorking)
        {
            base.Redo();
        }
    }

    public VectorGroup? TargetLayer()
    {
        if (ActiveLayer is { IsVisible: true, IsLocked: false } active && active.Parent == _document.Root)
        {
            return active;
        }

        return _document.Layers.OfType<VectorGroup>().LastOrDefault(l => l.IsVisible && !l.IsLocked);
    }

    // ---- Scene changes and the tree --------------------------------------------------------------------------

    private void OnSceneChanged()
    {
        var alive = _document.AllNodes().ToHashSet();
        if (_selection.Any(n => !alive.Contains(n)))
        {
            _selection = _selection.Where(alive.Contains).ToList();
            OnSelectionChanged();
        }
        else
        {
            RefreshProperties();
        }

        if (ActiveLayer is { } layer && !alive.Contains(layer))
        {
            ActiveLayer = _document.Layers.OfType<VectorGroup>().LastOrDefault();
        }

        SyncTree();
        DeleteLayerCommand.NotifyCanExecuteChanged();
        CombineCommand.NotifyCanExecuteChanged();
        ConvertToPathCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Brings the tree rows in line with the scene, reusing rows of nodes that still exist.</summary>
    private void SyncTree()
    {
        var used = new HashSet<VectorNode>();
        Sync(Tree, _document.Root, used);
        foreach (var stale in _items.Keys.Where(n => !used.Contains(n)).ToList())
        {
            _items[stale].Detach();
            _items.Remove(stale);
        }

        RebuildRows();

        void Sync(ObservableCollection<VectorNodeItem> rows, VectorGroup group, HashSet<VectorNode> seen)
        {
            var wanted = group.Children.Reverse().Select(child =>
            {
                seen.Add(child);
                if (!_items.TryGetValue(child, out var item))
                {
                    item = new VectorNodeItem(child, group == _document.Root);
                    item.ExpandedChanged += (_, _) => RebuildRows();
                    _items[child] = item;
                }

                if (child is VectorGroup nested)
                {
                    Sync(item.Children, nested, seen);
                }

                return item;
            }).ToList();
            if (!rows.SequenceEqual(wanted))
            {
                rows.Clear();
                foreach (var row in wanted)
                {
                    rows.Add(row);
                }
            }
        }
    }

    private void RebuildRows()
    {
        var rows = new List<VectorNodeItem>(_items.Count);
        Add(Tree, 0);
        if (!rows.SequenceEqual(Rows))
        {
            Rows = rows;
        }

        void Add(IEnumerable<VectorNodeItem> items, int depth)
        {
            foreach (var item in items)
            {
                item.Depth = depth;
                item.HasChildren = item.Children.Count > 0;
                rows.Add(item);
                if (item.IsExpanded)
                {
                    Add(item.Children, depth + 1);
                }
            }
        }
    }

    public VectorNodeItem? ItemFor(VectorNode node) => _items.GetValueOrDefault(node);

    /// <summary>Selection made in the tree: objects become the selection; a layer row becomes the active layer.</summary>
    public void SelectFromTree(IReadOnlyList<VectorNodeItem> items)
    {
        if (items.Count == 1 && items[0].IsLayer)
        {
            ActiveLayer = (VectorGroup)items[0].Node;
            SetSelection([]);
            RenameText = items[0].Name;
            return;
        }

        SetSelection(items.Where(i => !i.IsLayer).Select(i => i.Node));
    }

    [ObservableProperty]
    public partial string RenameText { get; set; } = string.Empty;

    private VectorNode? RenameTarget => _selection.Count == 1 ? _selection[0] : _selection.Count == 0 ? ActiveLayer : null;

    partial void OnRenameTextChanged(string value)
    {
        if (_syncing || RenameTarget is not { } node || node.Name == value || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var edit = new SceneEdit(_document, [node]);
        node.Name = value;
        edit.Commit("Vec_Rename");
    }

    partial void OnActiveLayerChanged(VectorGroup? value)
    {
        if (_selection.Count == 0 && value is not null)
        {
            _syncing = true;
            RenameText = value.Name;
            _syncing = false;
        }
    }

    // ---- Commands --------------------------------------------------------------------------------------------

    private bool CanActOnSelection() => _selection.Count > 0;

    [RelayCommand]
    private void SelectAll()
    {
        FinishGesture();
        SetSelection(_document.Layers.OfType<VectorGroup>().Where(l => l.IsVisible && !l.IsLocked)
            .SelectMany(l => l.Children).Where(c => c.IsVisible && !c.IsLocked));
    }

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void Deselect() => SetSelection([]);

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void ClearSelection()
    {
        if (Tool.IsWorking)
        {
            Tool.StepBack();
            return;
        }

        if (ActiveTool == VectorToolKind.DirectSelect && DirectTool.DeleteSelectedNodes())
        {
            return;
        }

        if (_selection.All(n => n.IsEffectivelyLocked))
        {
            Say("Status_ObjectLocked");
            return;
        }

        SceneOperations.Delete(_document, _selection.Where(n => !n.IsEffectivelyLocked), "Vec_Delete");
        SetSelection([]);
    }

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void Duplicate()
    {
        FinishGesture();
        SetSelection(SceneOperations.Duplicate(_document, _selection, 10, 10, "Vec_Duplicate"));
    }

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void Group()
    {
        FinishGesture();
        if (SceneOperations.Group(_document, _selection, Loc["VecObj_Group"], "Vec_Group") is { } group)
        {
            SetSelection([group]);
        }
    }

    private bool CanUngroup() => _selection.OfType<VectorGroup>().Any();

    [RelayCommand(CanExecute = nameof(CanUngroup))]
    private void Ungroup()
    {
        FinishGesture();
        SetSelection(SceneOperations.Ungroup(_document, _selection, "Vec_Ungroup"));
    }

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void BringForward() => SceneOperations.ChangeZOrder(_document, _selection, ZOrderMove.Forward, "Vec_Arrange");

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void SendBackward() => SceneOperations.ChangeZOrder(_document, _selection, ZOrderMove.Backward, "Vec_Arrange");

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void BringToFront() => SceneOperations.ChangeZOrder(_document, _selection, ZOrderMove.ToFront, "Vec_Arrange");

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void SendToBack() => SceneOperations.ChangeZOrder(_document, _selection, ZOrderMove.ToBack, "Vec_Arrange");

    /// <summary>Aligns to the selection's bounds, or to the artboard when only one object is selected.</summary>
    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void Align(AlignMode mode)
    {
        var nodes = SceneOperations.Topmost(_selection).Where(n => !n.IsEffectivelyLocked).ToList();
        var boxes = nodes.Select(n => SceneQuery.WorldBounds(n) ?? Rect2.Empty).ToList();
        var reference = nodes.Count == 1
            ? new Rect2(0, 0, _document.Artboard.Width, _document.Artboard.Height)
            : Rect2.UnionAll(boxes) ?? Rect2.Empty;
        MoveEach(nodes, Arrange.Align(boxes, mode, reference), "Vec_Align");
    }

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private void Distribute(string axis)
    {
        var nodes = SceneOperations.Topmost(_selection).Where(n => !n.IsEffectivelyLocked).ToList();
        var boxes = nodes.Select(n => SceneQuery.WorldBounds(n) ?? Rect2.Empty).ToList();
        MoveEach(nodes, Arrange.Distribute(boxes, axis == "H"), "Vec_Distribute");
    }

    private void MoveEach(List<VectorNode> nodes, IReadOnlyList<Point2> deltas, string description)
    {
        var edit = new SceneEdit(_document, nodes);
        for (var i = 0; i < nodes.Count; i++)
        {
            SceneOperations.ApplyWorld(nodes[i], Matrix2D.Translation(deltas[i].X, deltas[i].Y));
        }

        edit.Commit(description);
    }

    [RelayCommand]
    private void AddLayer()
    {
        var layer = new VectorGroup(Loc.Format("Doc_LayerN", _document.Layers.Count + 1));
        SceneOperations.Add(_document, _document.Root, layer, "Doc_AddLayer");
        ActiveLayer = layer;
        SetSelection([]);
    }

    private bool CanDeleteLayer() => _document.Layers.Count > 1 && ActiveLayer is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteLayer))]
    private void DeleteLayer()
    {
        if (ActiveLayer is not { } layer)
        {
            return;
        }

        FinishGesture();
        if (layer.IsLocked)
        {
            Say("Status_LayerLocked");
            return;
        }

        var edit = new SceneEdit(_document, groups: [_document.Root]);
        _document.Root.Children.Remove(layer);
        edit.Commit("Cmd_DeleteLayer");
    }

    [RelayCommand]
    private void ToggleVisible(VectorNodeItem item) => Toggle(item.Node, n => n.IsVisible = !n.IsVisible, "Layer_Visible");

    [RelayCommand]
    private void ToggleLocked(VectorNodeItem item) => Toggle(item.Node, n => n.IsLocked = !n.IsLocked, "Layer_Locked");

    private void Toggle(VectorNode node, Action<VectorNode> change, string description)
    {
        var edit = new SceneEdit(_document, [node]);
        change(node);
        edit.Commit(description);
        if (node.IsLocked || !node.IsVisible)
        {
            SetSelection(_selection.Where(n => n != node && !n.Ancestors().Contains(node)));
        }
    }

    [RelayCommand]
    private void ZoomIn() => ZoomAtCenter(Viewport.NextStep(Display.Viewport.Zoom));

    [RelayCommand]
    private void ZoomOut() => ZoomAtCenter(Viewport.PreviousStep(Display.Viewport.Zoom));

    [RelayCommand]
    private void FitToScreen()
    {
        var (w, h) = Display.ViewSize;
        if (w > 0)
        {
            Display.Viewport.Fit(w, h, (int)Math.Ceiling(_document.Artboard.Width), (int)Math.Ceiling(_document.Artboard.Height), 40);
        }
    }

    [RelayCommand]
    private void ActualSize()
    {
        var (w, h) = Display.ViewSize;
        Display.Viewport.Center(1, w, h, (int)Math.Ceiling(_document.Artboard.Width), (int)Math.Ceiling(_document.Artboard.Height));
    }

    private void ZoomAtCenter(double zoom)
    {
        var (w, h) = Display.ViewSize;
        Display.Viewport.ZoomAt(zoom, w / 2, h / 2);
    }

    ICommand ICanvasDocument.ZoomInCommand => ZoomInCommand;

    ICommand ICanvasDocument.ZoomOutCommand => ZoomOutCommand;

    ICommand ICanvasDocument.FitToScreenCommand => FitToScreenCommand;

    ICommand ICanvasDocument.ActualSizeCommand => ActualSizeCommand;

    ICommand ICanvasDocument.SelectAllCommand => SelectAllCommand;

    ICommand ICanvasDocument.DeselectCommand => DeselectCommand;

    ICommand ICanvasDocument.ClearSelectionCommand => ClearSelectionCommand;

    ICommand ICanvasDocument.ExportCommand => ExportCommand;

    ICommand ICanvasDocument.DuplicateCommand => DuplicateCommand;

    ICommand ICanvasDocument.GroupCommand => GroupCommand;

    ICommand ICanvasDocument.UngroupCommand => UngroupCommand;

    ICommand ICanvasDocument.AddPictureCommand => AddPictureCommand;

    ICommand ICanvasDocument.CutCommand => CutCommand;

    ICommand ICanvasDocument.CopyCommand => CopyCommand;

    ICommand ICanvasDocument.PasteCommand => PasteCommand;

    // ---- Canvas input ----------------------------------------------------------------------------------------

    private static readonly Dictionary<StandardCursorType, Cursor> Cursors = [];
    private StandardCursorType _cursorType = StandardCursorType.Arrow;

    /// <summary>Created on demand by the canvas (cursors need the windowing platform).</summary>
    public Cursor? Cursor
    {
        get
        {
            if (!Cursors.TryGetValue(_cursorType, out var cursor))
            {
                cursor = new Cursor(_cursorType);
                Cursors[_cursorType] = cursor;
            }

            return cursor;
        }
    }

    private void UpdateCursor(CanvasPointer input)
    {
        CursorText = $"{input.X:0.#}, {input.Y:0.#}";
        _cursorType = Tool.CursorAt(new Point2(input.X, input.Y));
    }

    void ICanvasInputHandler.PointerPressed(CanvasPointer input)
    {
        UpdateCursor(input);
        Tool.Pressed(input);
    }

    void ICanvasInputHandler.PointerMoved(CanvasPointer input, bool isPressed)
    {
        UpdateCursor(input);
        Tool.Moved(input, isPressed);
    }

    void ICanvasInputHandler.PointerReleased(CanvasPointer input)
    {
        Tool.Released(input);
        UpdateCursor(input);
    }

    void ICanvasInputHandler.PointerLeft() => CursorText = string.Empty;

    void ICanvasInputHandler.KeyDown(KeyEventArgs e)
    {
        if (Tool.Key(e.Key, e.KeyModifiers))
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
        }
        else if (e.Key == Key.Escape && _selection.Count > 0)
        {
            SetSelection([]);
            e.Handled = true;
        }
    }

    ICanvasOverlay? ICanvasInputHandler.CreateOverlay(Viewport viewport)
    {
        var overlay = new VectorOverlay(viewport);
        if (_selection.Count is > 0 and <= 200)
        {
            foreach (var shape in _selection.OfType<VectorShape>())
            {
                using var path = SceneQuery.WorldPath(shape);
                overlay.Outline(path);
            }
        }

        if (ActiveTool != VectorToolKind.DirectSelect && Frame() is { } frame)
        {
            overlay.Frame(frame, ActiveTool == VectorToolKind.Select && _selection.Any(n => !n.IsEffectivelyLocked));
        }

        Tool.DrawOverlay(overlay);
        return overlay.IsEmpty ? null : overlay;
    }
}
