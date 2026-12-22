namespace Pixelsaurr.Core.Commands;

/// <summary>
/// Changes one property through a setter. Consecutive changes to the same target and property merge
/// into a single undo step (slider drags, typing in a numeric box) until <see cref="UndoHistory.EndMerge"/>.
/// </summary>
public sealed class SetPropertyCommand<T>(object target, string propertyName, Action<T> setter, T oldValue, T newValue, string description)
    : IMergeableCommand
{
    private T _newValue = newValue;

    public string Description => description;

    public long EstimatedBytes => 0;

    public void Execute() => setter(_newValue);

    public void Undo() => setter(oldValue);

    public bool TryMerge(IUndoableCommand following)
    {
        if (following is SetPropertyCommand<T> other
            && ReferenceEquals(other.Target, Target)
            && other.PropertyName == PropertyName)
        {
            _newValue = other._newValue;
            return true;
        }

        return false;
    }

    public bool ChangesNothing => EqualityComparer<T>.Default.Equals(oldValue, _newValue);

    private object Target => target;

    private string PropertyName => propertyName;
}
