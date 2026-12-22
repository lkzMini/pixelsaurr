using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.Core.Commands;

namespace Pixelsaurr.Core.Documents;

public enum DocumentKind
{
    Raster,
    Vector,
    Video,
}

/// <summary>Common base for the three document types: identity, file path, history and dirty state.</summary>
public abstract partial class Document : ObservableObject
{
    private bool _dirtyWithoutHistory;

    protected Document(string title)
    {
        Title = title;
        History.Changed += (_, _) => OnPropertyChanged(nameof(IsDirty));
    }

    public Guid Id { get; init; } = Guid.NewGuid();

    public abstract DocumentKind Kind { get; }

    [ObservableProperty]
    public partial string Title { get; set; }

    /// <summary>Path of the .pixelsaurr file, or null if never saved.</summary>
    [ObservableProperty]
    public partial string? FilePath { get; set; }

    public UndoHistory History { get; } = new();

    public bool IsDirty => _dirtyWithoutHistory || History.IsDirty;

    /// <summary>Marks the document as changed without an undo step (e.g. recovered from autosave).</summary>
    public void MarkDirty()
    {
        _dirtyWithoutHistory = true;
        OnPropertyChanged(nameof(IsDirty));
    }

    /// <param name="savePoint">Captured when the save started; null = the current state.</param>
    public void MarkSaved(string filePath, SavePoint? savePoint = null)
    {
        FilePath = filePath;
        _dirtyWithoutHistory = false;
        History.MarkSaved(savePoint ?? History.CaptureSavePoint());
    }
}
