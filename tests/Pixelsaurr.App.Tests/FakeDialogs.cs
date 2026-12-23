using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.Tests;

internal sealed class FakeDialogs : IDialogService
{
    public List<(string Title, string Message)> Messages { get; } = [];

    public Queue<SaveChangesChoice> SaveChoices { get; } = new();

    public string? SavePath { get; set; }

    public Document? NewDocument { get; set; }

    public Func<IReadOnlyList<RecoverableDocument>, IReadOnlyList<RecoverableDocument>?> Recovery { get; set; } = d => d;

    public int SaveChangesQuestions { get; private set; }

    public Task<IReadOnlyList<string>> PickFilesToOpenAsync() => Task.FromResult(FilesToOpen);

    /// <summary>Answers one after the other, before <see cref="SavePath"/>.</summary>
    public Queue<string?> SavePaths { get; } = new();

    public List<string> SuggestedNames { get; } = [];

    public Task<string?> PickSavePathAsync(string suggestedName)
    {
        SuggestedNames.Add(suggestedName);
        return Task.FromResult(SavePaths.TryDequeue(out var path) ? path : SavePath);
    }

    public IReadOnlyList<string> MediaToImport { get; set; } = [];

    public string? ReplacementFile { get; set; }

    public string? Folder { get; set; }

    public Task<IReadOnlyList<string>> PickMediaFilesAsync() => Task.FromResult(MediaToImport);

    public IReadOnlyList<string> Pictures { get; set; } = [];

    public ClipboardContent? Clipboard { get; set; }

    public Task<IReadOnlyList<string>> PickPicturesAsync() => Task.FromResult(Pictures);

    public Task CopyAsync(ClipboardContent content)
    {
        Clipboard = content;
        return Task.CompletedTask;
    }

    public Task<ClipboardContent?> PasteAsync() => Task.FromResult(Clipboard);

    public Task<string?> PickReplacementFileAsync(string missingName) => Task.FromResult(ReplacementFile);

    public Task<string?> PickFolderAsync(string title) => Task.FromResult(Folder);

    public Task<SaveChangesChoice> AskSaveChangesAsync(string documentTitle)
    {
        SaveChangesQuestions++;
        return Task.FromResult(SaveChoices.Dequeue());
    }

    public bool StopsExport { get; set; }

    public int StopExportQuestions { get; private set; }

    public Task<bool> AskStopExportAsync(string documentTitle)
    {
        StopExportQuestions++;
        return Task.FromResult(StopsExport);
    }

    public bool Confirms { get; set; } = true;

    public List<string> Confirmations { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string action, string actionTip)
    {
        Confirmations.Add(message);
        return Task.FromResult(Confirms);
    }

    public List<string> Opened { get; } = [];

    public Task<bool> OpenWithSystemAsync(string path)
    {
        Opened.Add(path);
        return Task.FromResult(true);
    }

    public Task ShowMessageAsync(string title, string message)
    {
        Messages.Add((title, message));
        return Task.CompletedTask;
    }

    public Task<Document?> AskNewDocumentAsync(DocumentKind kind) => Task.FromResult(NewDocument);

    public Task ShowSettingsAsync(SettingsViewModel settings) => Task.CompletedTask;

    public Task ShowShortcutsAsync() => Task.CompletedTask;

    /// <summary>Answers dialogs by view model type; unanswered dialogs are cancelled.</summary>
    public Dictionary<Type, Func<object, object?>> DialogAnswers { get; } = [];

    public string? ExportPath { get; set; }

    public Task<TResult?> ShowDialogAsync<TResult>(DialogViewModel<TResult> viewModel)
        where TResult : class =>
        Task.FromResult(DialogAnswers.TryGetValue(viewModel.GetType(), out var answer) ? (TResult?)answer(viewModel) : null);

    public Action<string>? OnPickExport { get; set; }

    public Task<string?> PickExportPathAsync(string suggestedName, Imaging.ExportFormat format)
    {
        OnPickExport?.Invoke(suggestedName);
        return Task.FromResult(ExportPath);
    }

    public Task<string?> PickSaveFileAsync(string suggestedName, string extension, string typeLabel) => Task.FromResult(ExportPath);

    public IReadOnlyList<string> FilesToOpen { get; set; } = [];

    public Task<IReadOnlyList<RecoverableDocument>?> AskRecoveryAsync(IReadOnlyList<RecoverableDocument> documents) =>
        Task.FromResult(Recovery(documents));
}
