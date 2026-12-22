using System.Collections.ObjectModel;

namespace Pixelsaurr.Core.Commands;

public sealed class InsertItemCommand<T>(ObservableCollection<T> collection, int index, T item, string description, long estimatedBytes = 0)
    : IUndoableCommand
{
    public string Description => description;

    public long EstimatedBytes => estimatedBytes;

    public void Execute() => collection.Insert(index, item);

    public void Undo() => collection.RemoveAt(index);
}

public sealed class RemoveItemCommand<T>(ObservableCollection<T> collection, int index, string description, long estimatedBytes = 0)
    : IUndoableCommand
{
    private readonly T _item = collection[index];

    public string Description => description;

    public long EstimatedBytes => estimatedBytes;

    public void Execute() => collection.RemoveAt(index);

    public void Undo() => collection.Insert(index, _item);
}

public sealed class MoveItemCommand<T>(ObservableCollection<T> collection, int fromIndex, int toIndex, string description)
    : IUndoableCommand
{
    public string Description => description;

    public long EstimatedBytes => 0;

    public void Execute() => collection.Move(fromIndex, toIndex);

    public void Undo() => collection.Move(toIndex, fromIndex);
}
