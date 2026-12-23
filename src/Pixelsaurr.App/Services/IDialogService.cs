using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.Services;

public enum SaveChangesChoice
{
    Save,
    DontSave,
    Cancel,
}

/// <summary>Everything the view models need from windows and pickers, so they can be tested without a UI.</summary>
public interface IDialogService
{
    Task<IReadOnlyList<string>> PickFilesToOpenAsync();

    Task<string?> PickSavePathAsync(string suggestedName);

    /// <summary>Choose media files to import into a video project; empty if cancelled.</summary>
    Task<IReadOnlyList<string>> PickMediaFilesAsync();

    /// <summary>Choose pictures (or SVG drawings) to add to the open document; empty if cancelled.</summary>
    Task<IReadOnlyList<string>> PickPicturesAsync();

    Task CopyAsync(ClipboardContent content);

    /// <summary>What is on the clipboard; null when it holds nothing the app can use.</summary>
    Task<ClipboardContent?> PasteAsync();

    /// <summary>Choose one file to replace a missing one; null if cancelled.</summary>
    Task<string?> PickReplacementFileAsync(string missingName);

    /// <summary>Choose a folder to search; null if cancelled.</summary>
    Task<string?> PickFolderAsync(string title);

    Task<SaveChangesChoice> AskSaveChangesAsync(string documentTitle);

    /// <summary>Whether to give up an export that is running, because its project is being closed.</summary>
    Task<bool> AskStopExportAsync(string documentTitle);

    /// <summary>Opens a file with its usual program, or a folder in the file manager. False if it is not there or nothing opens it.</summary>
    Task<bool> OpenWithSystemAsync(string path);

    /// <summary>Asks before doing something; false when the user prefers not to.</summary>
    Task<bool> ConfirmAsync(string title, string message, string action, string actionTip);

    Task ShowMessageAsync(string title, string message);

    Task<Document?> AskNewDocumentAsync(DocumentKind kind);

    Task ShowSettingsAsync(SettingsViewModel settings);

    Task ShowShortcutsAsync();

    /// <summary>Shows the window that matches <paramref name="viewModel"/> and returns its result (null = cancelled).</summary>
    Task<TResult?> ShowDialogAsync<TResult>(DialogViewModel<TResult> viewModel)
        where TResult : class;

    Task<string?> PickExportPathAsync(string suggestedName, Imaging.ExportFormat format);

    /// <summary>Save picker for one file type; the extension is added when the user leaves it out.</summary>
    Task<string?> PickSaveFileAsync(string suggestedName, string extension, string typeLabel);

    /// <summary>
    /// Returns the documents the user chose to recover (the rest are discarded), or null if the dialog was
    /// dismissed without a decision, in which case everything is kept for the next start.
    /// </summary>
    Task<IReadOnlyList<RecoverableDocument>?> AskRecoveryAsync(IReadOnlyList<RecoverableDocument> documents);
}
