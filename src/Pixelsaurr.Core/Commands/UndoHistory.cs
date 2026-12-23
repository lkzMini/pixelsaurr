namespace Pixelsaurr.Core.Commands;

/// <summary>
/// Undo/redo history with a step limit and a memory limit. Commands dropped from the history are disposed
/// if they implement <see cref="IDisposable"/>.
/// </summary>
public sealed class UndoHistory
{
    public const int DefaultMaxSteps = 100;
    public const long DefaultMaxBytes = 1L << 30;

    private readonly LinkedList<Entry> _undo = new();
    private readonly Stack<Entry> _redo = new();

    // The state before the oldest command kept, and the state that was saved. Tokens, so a dropped command is not held.
    private object _baseState = new();
    private object _savedState;
    private long _bytes;

    public UndoHistory(int maxSteps = DefaultMaxSteps, long maxBytes = DefaultMaxBytes)
    {
        _savedState = _baseState;
        SetLimits(maxSteps, maxBytes);
    }

    /// <summary>A recorded command and the document state it leads to.</summary>
    private sealed class Entry(IUndoableCommand command)
    {
        public IUndoableCommand Command => command;

        /// <summary>What it was counted as: the estimate of a command can change with what the document has.</summary>
        public long Bytes { get; set; } = command.EstimatedBytes;

        public object State { get; set; } = new();

        public bool IsClosed { get; set; }
    }

    private object CurrentState => _undo.Last?.Value.State ?? _baseState;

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

    public string? UndoDescription => _undo.Last?.Value.Command.Description;

    public string? RedoDescription => _redo.TryPeek(out var entry) ? entry.Command.Description : null;

    /// <summary>True when the document differs from the last save point.</summary>
    public bool IsDirty => !ReferenceEquals(CurrentState, _savedState);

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

        if (_undo.Last?.Value is { Command: IMergeableCommand top } last
            && (!last.IsClosed || top.StaysOpen)
            && !ReferenceEquals(last.State, _savedState)
            && top.TryMerge(command))
        {
            // A save may have captured the state before the merge.
            last.State = new object();
            last.Bytes = top.EstimatedBytes;
            if (top.ChangesNothing)
            {
                _undo.RemoveLast();
            }

            RecountBytes();
        }
        else
        {
            var entry = new Entry(command);
            _undo.AddLast(entry);
            _bytes += entry.Bytes;
        }

        Trim();
        OnChanged();
    }

    /// <summary>The next command is an undo step of its own, even if it could merge with the last one.</summary>
    public void EndMerge()
    {
        if (_undo.Last?.Value is { } last)
        {
            last.IsClosed = true;
        }
    }

    public void Undo()
    {
        if (_undo.Last is not { } node)
        {
            return;
        }

        node.Value.Command.Undo();
        _undo.RemoveLast();
        _redo.Push(node.Value);
        Version++;
        OnChanged();
    }

    public void Redo()
    {
        if (!_redo.TryPop(out var entry))
        {
            return;
        }

        entry.Command.Execute();
        _undo.AddLast(entry);
        Version++;
        OnChanged();
    }

    public void MarkSaved() => MarkSaved(CaptureSavePoint());

    /// <summary>
    /// Captures the current state before a background save starts. Passing it to <see cref="MarkSaved(SavePoint)"/>
    /// afterwards keeps the document dirty if it was edited while saving.
    /// </summary>
    public SavePoint CaptureSavePoint() => new(CurrentState);

    public void MarkSaved(SavePoint savePoint)
    {
        ArgumentNullException.ThrowIfNull(savePoint);
        _savedState = savePoint.State;
        OnChanged();
    }

    public void Clear()
    {
        _baseState = CurrentState;
        foreach (var entry in _undo.Concat(_redo))
        {
            (entry.Command as IDisposable)?.Dispose();
        }

        _undo.Clear();
        _redo.Clear();
        _bytes = 0;
        Version++;
        OnChanged();
    }

    private void ClearRedo()
    {
        while (_redo.TryPop(out var entry))
        {
            _bytes -= entry.Bytes;
            (entry.Command as IDisposable)?.Dispose();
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
            _baseState = oldest.State;
            _bytes -= oldest.Bytes;
            (oldest.Command as IDisposable)?.Dispose();
            trimmed = true;
        }

        while (_redo.Count > 0 && _bytes > MaxBytes)
        {
            ClearRedo();
            trimmed = true;
        }

        return trimmed;
    }

    private void RecountBytes() => _bytes = _undo.Sum(e => e.Bytes) + _redo.Sum(e => e.Bytes);

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>Opaque marker of a history state, see <see cref="UndoHistory.CaptureSavePoint"/>.</summary>
public sealed class SavePoint
{
    internal SavePoint(object state)
    {
        State = state;
    }

    internal object State { get; }
}
