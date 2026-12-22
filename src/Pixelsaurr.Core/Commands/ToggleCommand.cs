namespace Pixelsaurr.Core.Commands;

/// <summary>Flips a flag as its own undo step: unlike <see cref="SetPropertyCommand{T}"/> it never merges with the next change.</summary>
public sealed class ToggleCommand(Action<bool> setter, bool newValue, string description) : IUndoableCommand
{
    public string Description => description;

    public long EstimatedBytes => 0;

    public void Execute() => setter(newValue);

    public void Undo() => setter(!newValue);
}
