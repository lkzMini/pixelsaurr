namespace Pixelsaurr.Core.Commands;

/// <summary>Several commands applied and undone as one step.</summary>
public sealed class CompositeCommand(string description, IReadOnlyList<IUndoableCommand> commands) : IUndoableCommand, IDisposable
{
    public string Description => description;

    public long EstimatedBytes => commands.Sum(c => c.EstimatedBytes);

    public void Execute()
    {
        foreach (var command in commands)
        {
            command.Execute();
        }
    }

    public void Undo()
    {
        for (var i = commands.Count - 1; i >= 0; i--)
        {
            commands[i].Undo();
        }
    }

    public void Dispose()
    {
        foreach (var command in commands)
        {
            (command as IDisposable)?.Dispose();
        }
    }
}
