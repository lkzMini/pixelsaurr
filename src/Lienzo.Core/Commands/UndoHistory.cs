namespace Lienzo.Core.Commands;

/// <summary>
/// Undo/redo history with a step limit and a memory limit. Commands dropped from the history are disposed
/// if they implement <see cref="IDisposable"/>.
/// </summary>
public sealed class UndoHistory
{
    public const int DefaultMaxSteps = 100;
    public const long DefaultMaxBytes = 1L << 30;

    private readonly LinkedList<IUndoableCommand> _undo = new();
    private readonly Stack<IUndoableCommand> _redo = new();
    private IUndoableCommand? _savedTop;
    private long _bytes;

    public UndoHistory(int maxSteps = DefaultMaxSteps, long maxBytes = DefaultMaxBytes)
    {
        SetLimits(maxSteps, maxBytes);
    }

    /// <summary>Raised after any change: execute, undo, redo, trim, clear or save point.</summary>
    public event EventHandler? Changed;

    public int MaxSteps { get; private set; }

    public long MaxBytes { get; private set; }

    /// <summary>Increments on every change to the document state through this stack.</summary>
    public long Version { get; private set; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public int UndoCount => _undo.Count;

    public int RedoCount => _redo.Count;

    public long TotalBytes => _bytes;

    public string? UndoDescription => _undo.Last?.Value.Description;

    public string? RedoDescription => _redo.TryPeek(out var command) ? command.Description : null;

    /// <summary>True when the document differs from the last save point.</summary>
    public bool IsDirty => !ReferenceEquals(_undo.Last?.Value, _savedTop);

    public void SetLimits(int maxSteps, long maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSteps, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        MaxSteps = maxSteps;
        MaxBytes = maxBytes;
        if (Trim())
        {
            OnChanged();
        }
    }

    /// <summary>Executes <paramref name="command"/> and records it.</summary>
    public void Execute(IUndoableCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Execute();
        Record(command);
    }

    /// <summary>Records a command whose effect has already been applied (e.g. a finished brush stroke).</summary>
    public void Record(IUndoableCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ClearRedo();
        Version++;

        if (_undo.Last?.Value is IMergeableCommand top
            && !ReferenceEquals(top, _savedTop)
            && top.TryMerge(command))
        {
            RecountBytes();
        }
        else
        {
            _undo.AddLast(command);
            _bytes += command.EstimatedBytes;
        }

        Trim();
        OnChanged();
    }

    public void Undo()
    {
        if (_undo.Last is not { } node)
        {
            return;
        }

        node.Value.Undo();
        _undo.RemoveLast();
        _redo.Push(node.Value);
        Version++;
        OnChanged();
    }

    public void Redo()
    {
        if (!_redo.TryPop(out var command))
        {
            return;
        }

        command.Execute();
        _undo.AddLast(command);
        Version++;
        OnChanged();
    }

    public void MarkSaved() => MarkSaved(CaptureSavePoint());

    /// <summary>
    /// Captures the current state before a background save starts. Passing it to <see cref="MarkSaved(SavePoint)"/>
    /// afterwards keeps the document dirty if it was edited while saving.
    /// </summary>
    public SavePoint CaptureSavePoint() => new(_undo.Last?.Value);

    public void MarkSaved(SavePoint savePoint)
    {
        ArgumentNullException.ThrowIfNull(savePoint);
        _savedTop = savePoint.Top;
        OnChanged();
    }

    public void Clear()
    {
        foreach (var command in _undo.Concat(_redo))
        {
            (command as IDisposable)?.Dispose();
        }

        _undo.Clear();
        _redo.Clear();
        _bytes = 0;
        Version++;
        OnChanged();
    }

    private void ClearRedo()
    {
        while (_redo.TryPop(out var command))
        {
            _bytes -= command.EstimatedBytes;
            (command as IDisposable)?.Dispose();
        }
    }

    /// <summary>Drops the oldest commands until both limits hold. Always keeps the most recent command.</summary>
    private bool Trim()
    {
        var trimmed = false;
        while (_undo.Count > 1 && (_undo.Count > MaxSteps || _bytes > MaxBytes))
        {
            var oldest = _undo.First!.Value;
            _undo.RemoveFirst();
            _bytes -= oldest.EstimatedBytes;
            (oldest as IDisposable)?.Dispose();
            trimmed = true;
        }

        while (_redo.Count > 0 && _bytes > MaxBytes)
        {
            ClearRedo();
            trimmed = true;
        }

        return trimmed;
    }

    private void RecountBytes() => _bytes = _undo.Sum(c => c.EstimatedBytes) + _redo.Sum(c => c.EstimatedBytes);

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>Opaque marker of a history state, see <see cref="UndoHistory.CaptureSavePoint"/>.</summary>
public sealed class SavePoint
{
    internal SavePoint(IUndoableCommand? top)
    {
        Top = top;
    }

    internal IUndoableCommand? Top { get; }
}
