using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Pixelsaurr.Core.Vector;

/// <summary>Everything a node can change, captured as one immutable value for undo.</summary>
public sealed record NodeState(string Name, bool IsVisible, bool IsLocked, double Opacity, Matrix2D Transform, ShapeGeometry? Geometry, ShapeStyle? Style);

/// <summary>
/// Base of the scene tree. Each node keeps its own transform (local → parent); geometry is never rewritten
/// when the node is moved, scaled or rotated.
/// </summary>
public abstract partial class VectorNode : ObservableObject
{
    protected VectorNode(string name)
    {
        Name = name;
    }

    public Guid Id { get; init; } = Guid.NewGuid();

    public VectorGroup? Parent { get; internal set; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLocked { get; set; }

    [ObservableProperty]
    public partial double Opacity { get; set; } = 1;

    [ObservableProperty]
    public partial Matrix2D Transform { get; set; } = Matrix2D.Identity;

    /// <summary>Local → document coordinates (this transform followed by every ancestor's).</summary>
    public Matrix2D WorldTransform => Parent is null ? Transform : Transform * Parent.WorldTransform;

    /// <summary>Transform of the parent chain only (what <see cref="Transform"/> is relative to).</summary>
    public Matrix2D ParentWorldTransform => Parent?.WorldTransform ?? Matrix2D.Identity;

    public bool IsEffectivelyVisible => IsVisible && (Parent?.IsEffectivelyVisible ?? true);

    public bool IsEffectivelyLocked => IsLocked || (Parent?.IsEffectivelyLocked ?? false);

    public IEnumerable<VectorNode> Ancestors()
    {
        for (var p = Parent; p is not null; p = p.Parent)
        {
            yield return p;
        }
    }

    public virtual NodeState Capture() => new(Name, IsVisible, IsLocked, Opacity, Transform, null, null);

    public virtual void Apply(NodeState state)
    {
        Name = state.Name;
        IsVisible = state.IsVisible;
        IsLocked = state.IsLocked;
        Opacity = state.Opacity;
        Transform = state.Transform;
    }

    /// <summary>A deep copy with new ids (duplicate, paste).</summary>
    public abstract VectorNode CloneNode();
}

public sealed class VectorGroup : VectorNode
{
    public VectorGroup(string name)
        : base(name)
    {
        Children.CollectionChanged += OnChildrenChanged;
    }

    /// <summary>Children, bottom to top.</summary>
    public ObservableCollection<VectorNode> Children { get; } = [];

    public IEnumerable<VectorNode> Descendants()
    {
        foreach (var child in Children)
        {
            yield return child;
            if (child is VectorGroup group)
            {
                foreach (var nested in group.Descendants())
                {
                    yield return nested;
                }
            }
        }
    }

    public override VectorNode CloneNode()
    {
        var copy = new VectorGroup(Name);
        copy.Apply(Capture());
        foreach (var child in Children)
        {
            copy.Children.Add(child.CloneNode());
        }

        return copy;
    }

    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var child in Children)
            {
                child.Parent = this;
            }

            return;
        }

        foreach (VectorNode old in e.OldItems ?? Array.Empty<VectorNode>())
        {
            if (old.Parent == this && !Children.Contains(old))
            {
                old.Parent = null;
            }
        }

        foreach (VectorNode added in e.NewItems ?? Array.Empty<VectorNode>())
        {
            added.Parent = this;
        }
    }
}

/// <summary>A visible object: geometry in local coordinates plus fill and stroke.</summary>
public sealed partial class VectorShape : VectorNode
{
    public VectorShape(string name, ShapeGeometry geometry, ShapeStyle? style = null)
        : base(name)
    {
        Geometry = geometry;
        Style = style ?? ShapeStyle.Default;
    }

    [ObservableProperty]
    public partial ShapeGeometry Geometry { get; set; }

    [ObservableProperty]
    public partial ShapeStyle Style { get; set; }

    public override NodeState Capture() => base.Capture() with { Geometry = Geometry, Style = Style };

    public override void Apply(NodeState state)
    {
        base.Apply(state);
        Geometry = state.Geometry ?? Geometry;
        Style = state.Style ?? Style;
    }

    public override VectorNode CloneNode()
    {
        var copy = new VectorShape(Name, Geometry, Style);
        copy.Apply(Capture());
        return copy;
    }
}
