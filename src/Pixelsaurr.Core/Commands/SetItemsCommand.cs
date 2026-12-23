using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Commands;

/// <summary>
/// Gives the same value to one property of several layers or folders. Like <see cref="SetPropertyCommand{T}"/>,
/// consecutive changes of the same thing are one undo step.
/// </summary>
public sealed class SetItemsCommand<T>(IReadOnlyList<RasterItem> items, string propertyName, Func<RasterItem, T> get, Action<RasterItem, T> set, T value, string description)
    : IMergeableCommand
{
    private readonly T[] _before = [.. items.Select(get)];
    private T _value = value;

    public string Description => description;

    public long EstimatedBytes => 0;

    public bool ChangesNothing => _before.All(b => EqualityComparer<T>.Default.Equals(b, _value));

    private IReadOnlyList<RasterItem> Items => items;

    private string PropertyName => propertyName;

    public void Execute()
    {
        foreach (var item in items)
        {
            set(item, _value);
        }
    }

    public void Undo()
    {
        for (var i = 0; i < _before.Length; i++)
        {
            set(items[i], _before[i]);
        }
    }

    public bool TryMerge(IUndoableCommand following)
    {
        if (following is not SetItemsCommand<T> other || other.PropertyName != PropertyName || !other.Items.SequenceEqual(Items))
        {
            return false;
        }

        _value = other._value;
        return true;
    }
}
