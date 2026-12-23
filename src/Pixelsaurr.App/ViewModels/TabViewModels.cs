using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.ViewModels;

public abstract class TabViewModel : ObservableObject
{
    public abstract string Header { get; }

    public virtual bool IsClosable => true;

    /// <summary>Re-reads every localized text (after a language change).</summary>
    public void RefreshTexts() => OnPropertyChanged(string.Empty);

    protected static Localizer Loc => Localizer.Instance;
}

public sealed class StartPageViewModel(MainWindowViewModel main) : TabViewModel
{
    public MainWindowViewModel Main => main;

    public override string Header => Loc["Tab_Start"];

    public override bool IsClosable => false;
}

public sealed record RecentFileViewModel(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    public bool Exists => File.Exists(Path);
}

public abstract partial class DocumentViewModel : TabViewModel
{
    private CancellationTokenSource? _busy;

    protected DocumentViewModel(Document document, string embeddedMediaDirectory, IDialogService dialogs)
    {
        Document = document;
        Dialogs = dialogs;
        EmbeddedMediaDirectory = embeddedMediaDirectory;
        document.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
        document.History.Changed += (_, _) => OnPropertyChanged(nameof(HistoryText));
    }

    public Document Document { get; }

    protected IDialogService Dialogs { get; }

    /// <summary>A long operation (open, filter, resize, export) runs in the background; the view shows a cancellable overlay.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string BusyText { get; set; } = string.Empty;

    /// <summary>How much of the operation is done, 0–1; null when it is not known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBusyProgress))]
    public partial double? BusyProgress { get; set; }

    public bool HasBusyProgress => BusyProgress is not null;

    /// <summary>Last finished action shown in the status bar (e.g. "Exported to …").</summary>
    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [RelayCommand]
    private void CancelBusy() => _busy?.Cancel();

    /// <summary>
    /// Runs <paramref name="work"/> off the UI thread with the busy overlay. Returns null if it was cancelled
    /// or failed (the error is shown to the user, about <paramref name="file"/>). Only one operation runs at a time.
    /// </summary>
    protected async Task<T?> RunBusyAsync<T>(string text, Func<CancellationToken, T> work, string? file = null)
        where T : class
    {
        if (IsBusy)
        {
            return null;
        }

        using var cancellation = new CancellationTokenSource();
        _busy = cancellation;
        BusyText = text;
        BusyProgress = null;
        IsBusy = true;
        try
        {
            return await Task.Run(() => work(cancellation.Token), cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception e) when (e is Imaging.ImageException or IOException or UnauthorizedAccessException or ImageMagick.MagickException or Media.MediaException)
        {
            Log.Error("Background operation failed", e);
            await Dialogs.ShowMessageAsync(Loc["Error_Title"], ErrorMessages.ForFile(e, file ?? Document.Title));
            return null;
        }
        finally
        {
            IsBusy = false;
            _busy = null;
        }
    }

    /// <summary>Folder where embedded recordings were extracted; deleted when the tab closes.</summary>
    public string EmbeddedMediaDirectory { get; }

    public override string Header => Document.IsDirty ? $"{Document.Title} •" : Document.Title;

    public abstract string KindLabel { get; }

    public abstract string Summary { get; }

    public string FileText => Document.FilePath ?? Loc["Doc_NotSaved"];

    public string HistoryText => Loc.Format("Doc_History", Document.History.UndoCount, FormatBytes(Document.History.TotalBytes));

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    /// <summary>Saves of one document go one after the other, so an older state never replaces a newer one.</summary>
    public SemaphoreSlim SaveTurn { get; } = new(1, 1);

    protected static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };

    protected void Execute(IUndoableCommand command) => Document.History.Execute(command);

    /// <summary>Completes anything in progress that would change the document, before asking to save or closing it.</summary>
    public virtual void FinishPendingWork() => FinishGesture();

    /// <summary>Completes what the pointer is drawing (a brush stroke, an open path), so that saving or undoing sees it.</summary>
    public virtual void FinishGesture()
    {
    }

    public virtual void Undo() => Document.History.Undo();

    public virtual void Redo() => Document.History.Redo();

    /// <summary>Something that closing the tab would interrupt is running.</summary>
    public virtual bool HasBackgroundWork => false;

    /// <summary>Stops it and waits until it has left nothing behind.</summary>
    public virtual Task StopBackgroundWorkAsync() => Task.CompletedTask;

    /// <summary>Gets the files of the document ready to be saved as <paramref name="projectPath"/>.</summary>
    public virtual Task<PendingSave> PrepareSaveAsync(string projectPath) => Task.FromResult(PendingSave.Nothing);

    /// <summary>Releases what the tab owns (display caches); called when the tab closes.</summary>
    public virtual void Close()
    {
    }

    public static DocumentViewModel Create(Document document, string embeddedMediaDirectory, IDialogService dialogs, AppServices services) => document switch
    {
        RasterDocument raster => new RasterDocumentViewModel(raster, embeddedMediaDirectory, dialogs),
        VectorDocument vector => new VectorDocumentViewModel(vector, embeddedMediaDirectory, dialogs),
        VideoDocument video => new VideoDocumentViewModel(video, embeddedMediaDirectory, dialogs, services),
        _ => throw new NotSupportedException(document.GetType().Name),
    };
}
