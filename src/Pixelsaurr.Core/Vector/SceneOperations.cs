using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Vector;

public enum ZOrderMove
{
    Forward,
    Backward,
    ToFront,
    ToBack,
}

/// <summary>Structural edits of the scene; each one is recorded as a single undo step.</summary>
public static class SceneOperations
{
    /// <summary>Applies a document-space transform on top of the node's own (move, scale, rotate in world terms).</summary>
    public static void ApplyWorld(VectorNode node, Matrix2D world)
    {
        var parent = node.ParentWorldTransform;
        node.Transform = node.Transform * parent * world * parent.Invert();
    }

    /// <summary>Nodes sorted bottom to top as they are drawn.</summary>
    public static List<VectorNode> InDrawOrder(VectorDocument document, IEnumerable<VectorNode> nodes)
    {
        var order = document.AllNodes().Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i);
        return nodes.Where(order.ContainsKey).Distinct().OrderBy(n => order[n]).ToList();
    }

    /// <summary>Drops nodes whose ancestor is also in the list (moving a group already moves its children).</summary>
    public static List<VectorNode> Topmost(IEnumerable<VectorNode> nodes)
    {
        var set = nodes.ToHashSet();
        return set.Where(n => !n.Ancestors().Any(set.Contains)).ToList();
    }

    public static bool Translate(VectorDocument document, IEnumerable<VectorNode> nodes, double dx, double dy, string description)
    {
        var targets = Topmost(nodes);
        var edit = new SceneEdit(document, targets);
        foreach (var node in targets)
        {
            ApplyWorld(node, Matrix2D.Translation(dx, dy));
        }

        return edit.Commit(description);
    }

    public static void Delete(VectorDocument document, IEnumerable<VectorNode> nodes, string description)
    {
        var targets = Topmost(nodes).Where(n => n.Parent is not null && n.Parent != document.Root).ToList();
        var edit = new SceneEdit(document, groups: targets.Select(n => n.Parent!).Distinct());
        foreach (var node in targets)
        {
            node.Parent!.Children.Remove(node);
        }

        edit.Commit(description);
    }

    /// <summary>Copies each node right above its original, shifted by (dx, dy). Returns the copies.</summary>
    public static IReadOnlyList<VectorNode> Duplicate(VectorDocument document, IEnumerable<VectorNode> nodes, double dx, double dy, string description)
    {
        var targets = InDrawOrder(document, Topmost(nodes)).Where(n => n.Parent is not null && n.Parent != document.Root).ToList();
        var edit = new SceneEdit(document, groups: targets.Select(n => n.Parent!).Distinct());
        var copies = new List<VectorNode>();
        foreach (var node in targets)
        {
            var copy = node.CloneNode();
            var parent = node.Parent!;
            parent.Children.Insert(parent.Children.IndexOf(node) + 1, copy);
            ApplyWorld(copy, Matrix2D.Translation(dx, dy));
            copies.Add(copy);
        }

        edit.Commit(description);
        return copies;
    }

    /// <summary>
    /// Puts the nodes in a new group where the topmost of them was. Nodes from other groups keep their place on
    /// the page: their transforms are rewritten relative to the new parent.
    /// </summary>
    public static VectorGroup? Group(VectorDocument document, IEnumerable<VectorNode> nodes, string name, string description)
    {
        var targets = InDrawOrder(document, Topmost(nodes)).Where(n => n.Parent is not null && n.Parent != document.Root).ToList();
        if (targets.Count == 0)
        {
            return null;
        }

        var top = targets[^1];
        var parent = top.Parent!;
        var edit = new SceneEdit(document, targets, targets.Select(n => n.Parent!).Append(parent).Distinct());
        var worlds = targets.ToDictionary(n => n, n => n.WorldTransform);
        var index = parent.Children.IndexOf(top);
        var group = new VectorGroup(name);
        parent.Children.Insert(index + 1, group);
        var parentWorld = group.WorldTransform.Invert();
        foreach (var node in targets)
        {
            node.Parent!.Children.Remove(node);
            group.Children.Add(node);
            node.Transform = worlds[node] * parentWorld;
        }

        edit.Commit(description);
        return group;
    }

    /// <summary>Replaces each group by its children, keeping them where they are on the page. Returns the children.</summary>
    public static IReadOnlyList<VectorNode> Ungroup(VectorDocument document, IEnumerable<VectorNode> nodes, string description)
    {
        var groups = Topmost(nodes).OfType<VectorGroup>().Where(g => g.Parent is not null && g.Parent != document.Root).ToList();
        if (groups.Count == 0)
        {
            return [];
        }

        var children = groups.SelectMany(g => g.Children).ToList();
        var edit = new SceneEdit(document, children, groups.Select(g => g.Parent!).Concat(groups).Distinct());
        foreach (var group in groups)
        {
            var parent = group.Parent!;
            var index = parent.Children.IndexOf(group);
            var items = group.Children.ToList();
            group.Children.Clear();
            parent.Children.RemoveAt(index);
            foreach (var child in items)
            {
                child.Transform = child.Transform * group.Transform;
                child.Opacity *= group.Opacity;
                parent.Children.Insert(index++, child);
            }
        }

        edit.Commit(description);
        return children;
    }

    public static void ChangeZOrder(VectorDocument document, IEnumerable<VectorNode> nodes, ZOrderMove move, string description)
    {
        var targets = Topmost(nodes).Where(n => n.Parent is not null).ToList();
        var edit = new SceneEdit(document, groups: targets.Select(n => n.Parent!).Distinct());
        foreach (var parent in targets.Select(n => n.Parent!).Distinct())
        {
            var children = parent.Children.ToList();
            var selected = targets.Where(t => t.Parent == parent).ToHashSet();
            List<VectorNode> reordered;
            switch (move)
            {
                case ZOrderMove.ToFront:
                    reordered = [.. children.Where(c => !selected.Contains(c)), .. children.Where(selected.Contains)];
                    break;
                case ZOrderMove.ToBack:
                    reordered = [.. children.Where(selected.Contains), .. children.Where(c => !selected.Contains(c))];
                    break;
                case ZOrderMove.Forward:
                    reordered = [.. children];
                    for (var i = reordered.Count - 2; i >= 0; i--)
                    {
                        if (selected.Contains(reordered[i]) && !selected.Contains(reordered[i + 1]))
                        {
                            (reordered[i], reordered[i + 1]) = (reordered[i + 1], reordered[i]);
                        }
                    }

                    break;
                default:
                    reordered = [.. children];
                    for (var i = 1; i < reordered.Count; i++)
                    {
                        if (selected.Contains(reordered[i]) && !selected.Contains(reordered[i - 1]))
                        {
                            (reordered[i], reordered[i - 1]) = (reordered[i - 1], reordered[i]);
                        }
                    }

                    break;
            }

            for (var i = 0; i < reordered.Count; i++)
            {
                var current = parent.Children.IndexOf(reordered[i]);
                if (current != i)
                {
                    parent.Children.Move(current, i);
                }
            }
        }

        edit.Commit(description);
    }

    /// <summary>Adds a node on top of <paramref name="parent"/> as one undo step.</summary>
    public static void Add(VectorDocument document, VectorGroup parent, VectorNode node, string description, int? index = null)
    {
        var edit = new SceneEdit(document, groups: [parent]);
        parent.Children.Insert(index ?? parent.Children.Count, node);
        edit.Commit(description);
    }
}
