using Lienzo.App.Services;
using Lienzo.App.ViewModels;
using Lienzo.Core.Autosave;
using Lienzo.Core.Documents;

namespace Lienzo.App.Tests;

internal sealed class FakeDialogs : IDialogService
{
    public List<(string Title, string Message)> Messages { get; } = [];

    public Queue<SaveChangesChoice> SaveChoices { get; } = new();

    public string? SavePath { get; set; }

    public Document? NewDocument { get; set; }

    public Func<IReadOnlyList<RecoverableDocument>, IReadOnlyList<RecoverableDocument>?> Recovery { get; set; } = d => d;

    public int SaveChangesQuestions { get; private set; }

    public Task<IReadOnlyList<string>> PickFilesToOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);

    public Task<string?> PickSavePathAsync(string suggestedName) => Task.FromResult(SavePath);

    public Task<SaveChangesChoice> AskSaveChangesAsync(string documentTitle)
    {
        SaveChangesQuestions++;
        return Task.FromResult(SaveChoices.Dequeue());
    }

    public Task ShowMessageAsync(string title, string message)
    {
        Messages.Add((title, message));
        return Task.CompletedTask;
    }

    public Task<Document?> AskNewDocumentAsync(DocumentKind kind) => Task.FromResult(NewDocument);

    public Task ShowSettingsAsync(SettingsViewModel settings) => Task.CompletedTask;

    public Task ShowShortcutsAsync() => Task.CompletedTask;

    public Task<IReadOnlyList<RecoverableDocument>?> AskRecoveryAsync(IReadOnlyList<RecoverableDocument> documents) =>
        Task.FromResult(Recovery(documents));
}
