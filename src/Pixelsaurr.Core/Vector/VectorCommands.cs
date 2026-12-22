using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Vector;

/// <summary>Changes of node state (move, style, geometry…) applied and undone as one step.</summary>
public sealed class ChangeNodesCommand(VectorDocument document, string description, IReadOnlyList<(VectorNode Node, NodeState Before, NodeState After)> changes)
    : IUndoableCommand
{
    public string Description => description;

    public long EstimatedBytes => 256L * changes.Count;

    public IReadOnlyList<(VectorNode Node, NodeState Before, NodeState After)> Changes => changes;

    public void Execute()
    {
        foreach (var (node, _, after) in changes)
        {
            node.Apply(after);
        }

        document.NotifySceneChanged();
    }

    public void Undo()
    {
        foreach (var (node, before, _) in changes)
        {
            node.Apply(before);
        }

        document.NotifySceneChanged();
    }
}

/// <summary>New children lists for some groups (insert, delete, reorder, group, ungroup).</summary>
public sealed class ReplaceChildrenCommand(VectorDocument document, string description, IReadOnlyList<(VectorGroup Group, IReadOnlyList<VectorNode> Before, IReadOnlyList<VectorNode> After)> changes)
    : IUndoableCommand
{
    public string Description => description;

    public long EstimatedBytes => 128L * changes.Sum(c => c.Before.Count + c.After.Count);

    public void Execute()
    {
        foreach (var (group, _, after) in changes)
        {
            Set(group, after);
        }

        document.NotifySceneChanged();
    }

    public void Undo()
    {
        for (var i = changes.Count - 1; i >= 0; i--)
        {
            Set(changes[i].Group, changes[i].Before);
        }

        document.NotifySceneChanged();
    }

    private static void Set(VectorGroup group, IReadOnlyList<VectorNode> children)
    {
        if (group.Children.SequenceEqual(children))
        {
            return;
        }

        foreach (var child in children)
        {
            if (child.Parent is { } parent && parent != group)
            {
                parent.Children.Remove(child);
            }
        }

        group.Children.Clear();
        foreach (var child in children)
        {
            group.Children.Add(child);
        }
    }
}

/// <summary>
/// Records an edit made directly on live nodes (a drag, a dialog) and turns it into one undo step at the end:
/// state of nodes and children of groups are captured when the edit begins and compared when it finishes.
/// </summary>
public sealed class SceneEdit
{
    private readonly VectorDocument _document;
    private readonly Dictionary<VectorNode, NodeState> _nodes = [];
    private readonly Dictionary<VectorGroup, VectorNode[]> _groups = [];

    public SceneEdit(VectorDocument document, IEnumerable<VectorNode>? nodes = null, IEnumerable<VectorGroup>? groups = null)
    {
        _document = document;
        foreach (var node in nodes ?? [])
        {
            Track(node);
        }

        foreach (var group in groups ?? [])
        {
            TrackChildren(group);
        }
    }

    public void Track(VectorNode node) => _nodes.TryAdd(node, node.Capture());

    public void TrackChildren(VectorGroup group) => _groups.TryAdd(group, [.. group.Children]);

    /// <summary>Puts every tracked node and group back as it was (a cancelled drag).</summary>
    public void Revert()
    {
        var command = Build("revert");
        command?.Undo();
    }

    /// <summary>The finished edit as an already-applied command, or null when nothing changed.</summary>
    public IUndoableCommand? Build(string description)
    {
        var structure = _groups
            .Where(g => !g.Key.Children.SequenceEqual(g.Value))
            .Select(g => (g.Key, (IReadOnlyList<VectorNode>)g.Value, (IReadOnlyList<VectorNode>)[.. g.Key.Children]))
            .ToList();
        var states = _nodes
            .Select(n => (n.Key, n.Value, After: n.Key.Capture()))
            .Where(n => n.Value != n.After)
            .ToList();
        if (structure.Count == 0 && states.Count == 0)
        {
            return null;
        }

        var commands = new List<IUndoableCommand>();
        if (structure.Count > 0)
        {
            commands.Add(new ReplaceChildrenCommand(_document, description, structure));
        }

        if (states.Count > 0)
        {
            commands.Add(new ChangeNodesCommand(_document, description, states));
        }

        return commands.Count == 1 ? commands[0] : new CompositeCommand(description, commands);
    }

    /// <summary>Records the finished edit in the document history (one step). Returns false when nothing changed.</summary>
    public bool Commit(string description)
    {
        if (Build(description) is not { } command)
        {
            return false;
        }

        _document.History.Record(command);
        _document.NotifySceneChanged();
        return true;
    }
}
