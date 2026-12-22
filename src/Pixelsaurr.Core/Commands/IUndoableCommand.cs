namespace Pixelsaurr.Core.Commands;

/// <summary>A reversible change to a document. Same contract in raster, vector and video modes.</summary>
public interface IUndoableCommand
{
    /// <summary>Resource key of the user-facing description (shown in Edit → Undo).</summary>
    string Description { get; }

    /// <summary>Approximate memory retained by this command while it stays in the history, in bytes.</summary>
    long EstimatedBytes { get; }

    void Execute();

    void Undo();
}

/// <summary>A command that can absorb a following command of the same kind (e.g. consecutive slider changes).</summary>
public interface IMergeableCommand : IUndoableCommand
{
    /// <summary>Tries to fold <paramref name="following"/> (already executed) into this command.</summary>
    bool TryMerge(IUndoableCommand following);

    /// <summary>After merging, everything is back as it was before: there is nothing to undo.</summary>
    bool ChangesNothing => false;

    /// <summary>It goes on absorbing after <see cref="UndoHistory.EndMerge"/>: something adjusted in many ways that is a single step.</summary>
    bool StaysOpen => false;
}
