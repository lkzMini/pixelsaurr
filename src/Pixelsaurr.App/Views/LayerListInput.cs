using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.Views;

/// <summary>The list of layers: keeps its selection in step with the document, and drags rows to another place.</summary>
public sealed class LayerListInput
{
    private const double DragDistance = 5;
    private const double ScrollMargin = 18;
    private const double ScrollStep = 8;

    private readonly ListBox _list;
    private readonly Action _rename;
    private RasterDocumentViewModel? _viewModel;
    private bool _syncing;
    private LayerRow? _pressed;
    private Point _start;
    private bool _isDragging;
    private bool _wasSelected;
    private LayerRow? _target;

    public LayerListInput(ListBox list, Action rename)
    {
        (_list, _rename) = (list, rename);
        list.SelectionChanged += (_, _) => OnListSelectionChanged();
        list.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        list.PointerCaptureLost += (_, _) => EndDrag();
        list.DoubleTapped += (_, e) =>
        {
            if (RowOf(e.Source) is not null)
            {
                _rename();
            }
        };
        list.KeyDown += OnKeyDown;
    }

    public void Attach(RasterDocumentViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.SelectedItemsChanged -= OnItemsChanged;
        }

        _viewModel = viewModel;
        if (viewModel is not null)
        {
            viewModel.SelectedItemsChanged += OnItemsChanged;
            OnItemsChanged(this, EventArgs.Empty);
        }
    }

    private void OnListSelectionChanged()
    {
        if (!_syncing && _viewModel is { IsArrangingRows: false })
        {
            _syncing = true;
            _viewModel.SelectRows(_list.SelectedItems?.OfType<LayerRow>().ToList() ?? []);
            _syncing = false;
        }
    }

    private void OnItemsChanged(object? sender, EventArgs e)
    {
        if (_syncing || _viewModel is null || _list.SelectedItems is not { } selected)
        {
            return;
        }

        _syncing = true;
        var rows = _viewModel.Rows.Where(r => _viewModel.SelectedItems.Contains(r.Item)).ToList();
        if (!rows.SequenceEqual(selected.OfType<LayerRow>()))
        {
            selected.Clear();
            rows.ForEach(r => selected.Add(r));
        }

        if (rows.Count > 0)
        {
            _list.ScrollIntoView(rows[0]);
        }

        _syncing = false;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed || RowOf(e.Source) is not { } row)
        {
            return;
        }

        (_pressed, _start) = (row, e.GetPosition(_list));

        // Pressing one of several chosen rows may be the start of dragging them all: it is chosen alone when released.
        _wasSelected = e.KeyModifiers == KeyModifiers.None && _list.SelectedItems is { Count: > 1 } selected && selected.Contains(row);
        e.Handled = _wasSelected;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is null || _viewModel is null)
        {
            return;
        }

        var position = e.GetPosition(_list);
        if (!_isDragging)
        {
            if (Math.Abs(position.Y - _start.Y) < DragDistance)
            {
                return;
            }

            _isDragging = true;
            e.Pointer.Capture(_list);
            _list.Cursor = new Cursor(StandardCursorType.DragMove);
        }

        if (_list.Scroll is { } scroll)
        {
            var step = position.Y < ScrollMargin ? -ScrollStep : position.Y > _list.Bounds.Height - ScrollMargin ? ScrollStep : 0;
            scroll.Offset = scroll.Offset.WithY(Math.Clamp(scroll.Offset.Y + step, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        }

        ShowTarget(TargetAt(position));
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pressed is not { } pressed || _viewModel is null)
        {
            return;
        }

        var (isDragging, target, place, wasSelected) = (_isDragging, _target, _target?.Drop, _wasSelected);
        EndDrag();
        if (isDragging)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
            if (target is not null && place is { } drop)
            {
                _viewModel.DropItems(Dragged(pressed), target.Item, drop);
            }
        }
        else if (wasSelected)
        {
            _viewModel.Select(pressed.Item);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isDragging)
        {
            EndDrag();
            e.Handled = true;
        }
        else if (e.Key == Key.F2)
        {
            _rename();
            e.Handled = true;
        }
    }

    private void EndDrag()
    {
        (_pressed, _isDragging, _wasSelected) = (null, false, false);
        _list.Cursor = null;
        ShowTarget(null);
    }

    /// <summary>All the chosen rows when the one being dragged is among them.</summary>
    private IReadOnlyList<RasterItem> Dragged(LayerRow row) => _viewModel!.SelectedItems.Contains(row.Item) ? _viewModel.SelectedItems : [row.Item];

    private void ShowTarget((LayerRow Row, DropPlace Place)? target)
    {
        if (_target is not null && _target != target?.Row)
        {
            _target.Drop = null;
        }

        _target = target?.Row;
        if (_target is not null)
        {
            _target.Drop = target!.Value.Place;
        }
    }

    /// <summary>Null where what is being dragged cannot go.</summary>
    private (LayerRow Row, DropPlace Place)? TargetAt(Point position)
    {
        var rows = _viewModel!.Rows;
        (LayerRow Row, DropPlace Place)? target = null;
        foreach (var row in rows)
        {
            if (_list.ContainerFromItem(row) is not { } container || container.TranslatePoint(default, _list) is not { } corner
                || position.Y < corner.Y || position.Y >= corner.Y + container.Bounds.Height)
            {
                continue;
            }

            target = (row, PlaceAt((position.Y - corner.Y) / container.Bounds.Height, row));
        }

        if (target is null && position.Y > 0 && rows.LastOrDefault(r => r.Depth == 0) is { } last)
        {
            target = (last, DropPlace.Below);
        }

        return target is { } t && _viewModel.CanDrop(Dragged(_pressed!), t.Row.Item, t.Place) ? t : null;
    }

    private static DropPlace PlaceAt(double part, LayerRow row) => row switch
    {
        { IsFolder: false } => part < 0.5 ? DropPlace.Above : DropPlace.Below,
        _ when part < 0.25 => DropPlace.Above,
        { IsExpanded: false } when part >= 0.75 => DropPlace.Below,
        _ => DropPlace.Inside,
    };

    /// <summary>The row something is on, unless it is one of its buttons.</summary>
    private static LayerRow? RowOf(object? source) =>
        source is Visual visual && visual.FindAncestorOfType<Avalonia.Controls.Primitives.ToggleButton>(true) is null
            ? visual.FindAncestorOfType<ListBoxItem>(true)?.DataContext as LayerRow
            : null;
}
