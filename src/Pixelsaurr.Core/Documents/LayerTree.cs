namespace Pixelsaurr.Core.Documents;

/// <summary>A layer, or a folder with what it has inside, bottom to top. It never changes: another arrangement is another tree.</summary>
public sealed record LayerNode(RasterItem Item, IReadOnlyList<LayerNode> Children)
{
    public LayerNode(RasterItem item)
        : this(item, [])
    {
    }

    public bool IsFolder => Item is RasterFolder;

    /// <summary>The item and everything inside it, from the bottom up, each folder after what it has inside.</summary>
    public IEnumerable<LayerNode> All() => Children.SelectMany(c => c.All()).Append(this);
}

public enum DropPlace
{
    /// <summary>In front of an item, at its level.</summary>
    Above,

    /// <summary>Behind an item, at its level.</summary>
    Below,

    /// <summary>In a folder, in front of what it has.</summary>
    Inside,
}

/// <summary>Questions and changes on arrangements of layers and folders.</summary>
public static class LayerTree
{
    public static IEnumerable<LayerNode> All(this IEnumerable<LayerNode> tree) => tree.SelectMany(n => n.All());

    public static IEnumerable<RasterLayer> Layers(this IEnumerable<LayerNode> tree) => tree.All().Select(n => n.Item).OfType<RasterLayer>();

    public static LayerNode? Find(this IEnumerable<LayerNode> tree, RasterItem item) => tree.All().FirstOrDefault(n => n.Item == item);

    /// <summary>The folders an item is in, from the outermost one.</summary>
    public static IReadOnlyList<RasterFolder> FoldersOf(this IReadOnlyList<LayerNode> tree, RasterItem item)
    {
        ArgumentNullException.ThrowIfNull(tree);
        foreach (var node in tree)
        {
            if (node.Item == item)
            {
                return [];
            }

            if (node.Item is RasterFolder folder && node.Children.Find(item) is not null)
            {
                return [folder, .. node.Children.FoldersOf(item)];
            }
        }

        return [];
    }

    /// <summary>What is next to an item, itself included, bottom to top.</summary>
    public static IReadOnlyList<LayerNode> SiblingsOf(this IReadOnlyList<LayerNode> tree, RasterItem item) =>
        tree.FoldersOf(item) is [.., var folder] ? tree.Find(folder)!.Children : tree;

    /// <summary>The item can be seen, as far as it and its folders say.</summary>
    public static bool IsShown(this IReadOnlyList<LayerNode> tree, RasterItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.IsVisible && tree.FoldersOf(item).All(f => f.IsVisible);
    }

    /// <summary>What keeps an item from being changed: itself, a folder it is in, or something inside it.</summary>
    public static RasterItem? LockOn(this IReadOnlyList<LayerNode> tree, RasterItem item) =>
        tree.FoldersOf(item).FirstOrDefault(f => f.IsLocked) ?? (tree.Find(item) is { } node ? node.All().Reverse().Select(n => n.Item).FirstOrDefault(i => i.IsLocked) : null);

    /// <summary>The items without those that are inside another one of them, bottom to top.</summary>
    public static IReadOnlyList<LayerNode> Outermost(this IReadOnlyList<LayerNode> tree, IReadOnlyCollection<RasterItem> items)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return [.. tree.SelectMany(n => items.Contains(n.Item) ? [n] : n.Children.Outermost(items))];
    }

    /// <summary>The same arrangement with other items; null leaves one out, with what it has inside.</summary>
    public static IReadOnlyList<LayerNode> Replace(this IReadOnlyList<LayerNode> tree, Func<RasterItem, RasterItem?> change)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(change);
        return [.. tree.Select(n => change(n.Item) is { } item ? new LayerNode(item, n.Children.Replace(change)) : null).OfType<LayerNode>()];
    }

    public static IReadOnlyList<LayerNode> Replace(this IReadOnlyList<LayerNode> tree, RasterItem item, RasterItem? by) => tree.Replace(i => i == item ? by : i);

    public static IReadOnlyList<LayerNode> Without(this IReadOnlyList<LayerNode> tree, IReadOnlyCollection<RasterItem> items) => tree.Replace(i => items.Contains(i) ? null : i);

    /// <summary>Puts <paramref name="nodes"/> next to <paramref name="target"/> or inside it; on top of everything when it is null.</summary>
    public static IReadOnlyList<LayerNode> Insert(this IReadOnlyList<LayerNode> tree, IReadOnlyList<LayerNode> nodes, RasterItem? target, DropPlace place)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(nodes);
        if (target is null)
        {
            return [.. tree, .. nodes];
        }

        return
        [
            .. tree.SelectMany<LayerNode, LayerNode>(n => n.Item != target
                ? [n with { Children = n.Children.Insert(nodes, target, place) }]
                : place switch
                {
                    DropPlace.Above => [n, .. nodes],
                    DropPlace.Below => [.. nodes, n],
                    _ => [n with { Children = [.. n.Children, .. nodes] }],
                }),
        ];
    }

    public static IReadOnlyList<LayerNode> InsertAbove(this IReadOnlyList<LayerNode> tree, RasterItem? target, params IReadOnlyList<LayerNode> nodes) =>
        tree.Insert(nodes, target, DropPlace.Above);

    /// <summary>Takes items to another place. Null when it cannot be: a folder does not go into itself, or it stays the same.</summary>
    public static IReadOnlyList<LayerNode>? Move(this IReadOnlyList<LayerNode> tree, IReadOnlyCollection<RasterItem> items, RasterItem target, DropPlace place)
    {
        var moved = tree.Outermost(items);
        if (moved.Count == 0 || moved.All().Any(n => n.Item == target) || (place == DropPlace.Inside && target is not RasterFolder))
        {
            return null;
        }

        var result = tree.Without(items).Insert(moved, target, place);
        return result.SameAs(tree) ? null : result;
    }

    /// <summary>Puts items together in a folder, where the topmost of them was.</summary>
    public static IReadOnlyList<LayerNode> Group(this IReadOnlyList<LayerNode> tree, IReadOnlyCollection<RasterItem> items, RasterFolder folder)
    {
        var moved = tree.Outermost(items);
        return tree.InsertAbove(moved[^1].Item, new LayerNode(folder, moved)).DropOutside(folder, items);
    }

    /// <summary>Leaves what a folder has where the folder was.</summary>
    public static IReadOnlyList<LayerNode> Ungroup(this IReadOnlyList<LayerNode> tree, RasterFolder folder)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return [.. tree.SelectMany<LayerNode, LayerNode>(n => n.Item == folder ? n.Children : [n with { Children = n.Children.Ungroup(folder) }])];
    }

    public static bool SameAs(this IReadOnlyList<LayerNode> tree, IReadOnlyList<LayerNode> other)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(other);
        return tree.Count == other.Count && tree.Zip(other).All(p => p.First.Item == p.Second.Item && p.First.Children.SameAs(p.Second.Children));
    }

    private static IReadOnlyList<LayerNode> DropOutside(this IReadOnlyList<LayerNode> tree, RasterFolder folder, IReadOnlyCollection<RasterItem> items) =>
        [.. tree.Where(n => n.Item == folder || !items.Contains(n.Item)).Select(n => n.Item == folder ? n : n with { Children = n.Children.DropOutside(folder, items) })];
}
