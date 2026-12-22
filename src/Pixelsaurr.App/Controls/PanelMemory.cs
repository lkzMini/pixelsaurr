using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Pixelsaurr.App.ViewModels;

namespace Pixelsaurr.App.Controls;

/// <summary>
/// Remembers how wide (or tall) the user left the panels of an editor. In a window too small for them they shrink,
/// without forgetting the size they had.
/// </summary>
public sealed class PanelMemory
{
    private readonly Control _view;
    private readonly Grid _grid;
    private readonly (DefinitionBase Panel, string Key)[] _panels;
    private readonly double[] _original;
    private readonly double[] _applied;

    private PanelMemory(Control view, Grid grid, (DefinitionBase Panel, string Key)[] panels)
    {
        (_view, _grid, _panels) = (view, grid, panels);
        _original = [.. panels.Select(p => Length(p.Panel).Value)];
        _applied = [.. _original];
        view.AttachedToVisualTree += (_, _) => Apply();
        grid.SizeChanged += (_, _) => Apply();
        grid.AddHandler(Thumb.DragCompletedEvent, OnDragCompleted, RoutingStrategies.Bubble);
    }

    /// <summary>Follows panels of a fixed size of <paramref name="grid"/>, next to a flexible one.</summary>
    public static void Attach(Control view, Grid grid, params (DefinitionBase Panel, string Key)[] panels) => _ = new PanelMemory(view, grid, panels);

    /// <summary>Follows how two flexible rows share the height: what is kept is the part of <paramref name="lower"/>, from 0 to 1.</summary>
    public static void AttachShare(Control view, Grid grid, RowDefinition upper, RowDefinition lower, string key)
    {
        view.AttachedToVisualTree += (_, _) =>
        {
            if (SizesFor(view)?.TryGetValue(key, out var share) == true && share < 1)
            {
                (upper.Height, lower.Height) = (new GridLength(1 - share, GridUnitType.Star), new GridLength(share, GridUnitType.Star));
            }
        };
        grid.AddHandler(Thumb.DragCompletedEvent, (_, e) =>
        {
            if (e.Source is GridSplitter splitter && splitter.GetVisualParent() == grid && SizesFor(view) is { } sizes)
            {
                sizes[key] = lower.ActualHeight / (upper.ActualHeight + lower.ActualHeight);
            }
        });
    }

    private static Dictionary<string, double>? SizesFor(Visual view) => (TopLevel.GetTopLevel(view)?.DataContext as MainWindowViewModel)?.PanelSizes;

    private Dictionary<string, double>? Sizes => SizesFor(_view);

    private bool AreColumns => _panels[0].Panel is ColumnDefinition;

    private void Apply()
    {
        var total = AreColumns ? _grid.Bounds.Width : _grid.Bounds.Height;
        if (total <= 0 || Sizes is not { } sizes)
        {
            return;
        }

        var wanted = _panels.Select((p, i) => Math.Clamp(sizes.GetValueOrDefault(p.Key, _original[i]), Minimum(p.Panel), Maximum(p.Panel))).ToArray();
        var definitions = AreColumns ? _grid.ColumnDefinitions.Cast<DefinitionBase>() : _grid.RowDefinitions;
        var others = definitions.Where(d => _panels.All(p => p.Panel != d))
            .Sum(d => Length(d) is { IsAbsolute: true, Value: var fixedSize } ? fixedSize : Length(d).IsAuto ? Actual(d) : Minimum(d));
        var excess = wanted.Sum() + others - total;
        var spare = _panels.Select((p, i) => wanted[i] - Minimum(p.Panel)).ToArray();
        for (var i = 0; i < _panels.Length; i++)
        {
            var size = excess > 0 && spare.Sum() > 0 ? wanted[i] - Math.Min(spare[i], excess * spare[i] / spare.Sum()) : wanted[i];
            _applied[i] = size;
            if (Length(_panels[i].Panel).Value != size)
            {
                SetLength(_panels[i].Panel, size);
            }
        }
    }

    private void OnDragCompleted(object? sender, VectorEventArgs e)
    {
        if (e.Source is not GridSplitter splitter || splitter.GetVisualParent() != _grid || Sizes is not { } sizes)
        {
            return;
        }

        for (var i = 0; i < _panels.Length; i++)
        {
            var size = Length(_panels[i].Panel).Value;
            if (Math.Abs(size - _applied[i]) >= 0.5)
            {
                sizes[_panels[i].Key] = _applied[i] = size;
            }
        }
    }

    private static GridLength Length(DefinitionBase definition) => definition is ColumnDefinition c ? c.Width : ((RowDefinition)definition).Height;

    private static double Minimum(DefinitionBase definition) => definition is ColumnDefinition c ? c.MinWidth : ((RowDefinition)definition).MinHeight;

    private static double Maximum(DefinitionBase definition) => definition is ColumnDefinition c ? c.MaxWidth : ((RowDefinition)definition).MaxHeight;

    private static double Actual(DefinitionBase definition) => definition is ColumnDefinition c ? c.ActualWidth : ((RowDefinition)definition).ActualHeight;

    private static void SetLength(DefinitionBase definition, double size)
    {
        if (definition is ColumnDefinition column)
        {
            column.Width = new GridLength(size);
        }
        else
        {
            ((RowDefinition)definition).Height = new GridLength(size);
        }
    }
}
