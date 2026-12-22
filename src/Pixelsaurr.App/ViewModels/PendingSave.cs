namespace Pixelsaurr.App.ViewModels;

/// <summary>What has to happen after the project file was written, or undone if it could not be.</summary>
public sealed record PendingSave(Action Commit, Action Rollback)
{
    public static PendingSave Nothing { get; } = new(() => { }, () => { });
}
