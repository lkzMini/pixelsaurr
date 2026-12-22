using System.Text.Json;
using System.Text.Json.Serialization;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;

namespace Pixelsaurr.Core.Autosave;

/// <summary>Metadata written next to each autosaved document.</summary>
public sealed record AutosaveInfo(Guid DocumentId, DocumentKind Kind, string Title, string? OriginalPath, DateTimeOffset SavedAt);

/// <summary>An autosaved document left behind by a session that did not exit cleanly.</summary>
public sealed record RecoverableDocument(AutosaveInfo Info, string ProjectFile, string SessionDirectory);

/// <summary>
/// Autosave files for one running instance, under <c>autosave/&lt;session&gt;/</c>. The session folder holds a
/// locked file for the lifetime of the process, so another instance can tell a live session from a crashed one.
/// A clean exit deletes the session folder; anything found later in an unlocked folder is recoverable.
/// </summary>
public sealed class AutosaveStore : IDisposable
{
    internal const string LockFileName = "session.lock";
    private const string InfoExtension = ".json";

    private readonly string _root;
    private readonly FileStream _lock;

    public AutosaveStore(string autosaveRoot)
    {
        _root = autosaveRoot;
        SessionDirectory = Path.Combine(autosaveRoot, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(SessionDirectory);
        _lock = new FileStream(Path.Combine(SessionDirectory, LockFileName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
    }

    public string SessionDirectory { get; }

    public static string ProjectFileFor(string directory, Guid documentId) => Path.Combine(directory, $"{documentId:N}{ProjectFormat.Extension}");

    public async Task SaveAsync(ProjectSerializer serializer, ProjectSnapshot snapshot, string? originalPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serializer);
        ArgumentNullException.ThrowIfNull(snapshot);
        var projectFile = ProjectFileFor(SessionDirectory, snapshot.DocumentId);
        await serializer.SaveAsync(snapshot, projectFile, cancellationToken).ConfigureAwait(false);
        var info = new AutosaveInfo(snapshot.DocumentId, snapshot.Kind, snapshot.Title, originalPath, DateTimeOffset.UtcNow);
        var infoFile = Path.ChangeExtension(projectFile, InfoExtension);
        await File.WriteAllBytesAsync(infoFile + ".tmp", JsonSerializer.SerializeToUtf8Bytes(info, AutosaveJsonContext.Default.AutosaveInfo), cancellationToken).ConfigureAwait(false);
        File.Move(infoFile + ".tmp", infoFile, overwrite: true);
    }

    /// <summary>Removes the autosave of a document that was saved or closed.</summary>
    public void Remove(Guid documentId)
    {
        var projectFile = ProjectFileFor(SessionDirectory, documentId);
        File.Delete(projectFile);
        File.Delete(Path.ChangeExtension(projectFile, InfoExtension));
    }

    /// <summary>Lists documents from sessions that are no longer running.</summary>
    public IReadOnlyList<RecoverableDocument> FindRecoverable()
    {
        if (!Directory.Exists(_root))
        {
            return [];
        }

        var result = new List<RecoverableDocument>();
        foreach (var directory in Directory.EnumerateDirectories(_root))
        {
            if (string.Equals(directory, SessionDirectory, StringComparison.Ordinal) || IsSessionAlive(directory))
            {
                continue;
            }

            var found = false;
            foreach (var infoFile in Directory.EnumerateFiles(directory, "*" + InfoExtension))
            {
                var projectFile = ProjectFormat.Extensions.Select(e => Path.ChangeExtension(infoFile, e)).FirstOrDefault(File.Exists);
                if (projectFile is not null && TryReadInfo(infoFile) is { } info)
                {
                    result.Add(new RecoverableDocument(info, projectFile, directory));
                    found = true;
                }
            }

            if (!found)
            {
                TryDeleteDirectory(directory);
            }
        }

        return [.. result.OrderByDescending(r => r.Info.SavedAt)];
    }

    /// <summary>Deletes a recoverable document's files (after it was recovered or discarded).</summary>
    public static void Discard(RecoverableDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        File.Delete(document.ProjectFile);
        File.Delete(Path.ChangeExtension(document.ProjectFile, InfoExtension));
        if (!Directory.EnumerateFiles(document.SessionDirectory, "*" + InfoExtension).Any())
        {
            TryDeleteDirectory(document.SessionDirectory);
        }
    }

    /// <summary>Clean exit: releases the lock and deletes this session's autosaves.</summary>
    public void Dispose()
    {
        _lock.Dispose();
        TryDeleteDirectory(SessionDirectory);
    }

    internal static bool IsSessionAlive(string directory)
    {
        try
        {
            using var probe = new FileStream(Path.Combine(directory, LockFileName), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static AutosaveInfo? TryReadInfo(string file)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(file), AutosaveJsonContext.Default.AutosaveInfo);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next cleanup; never fail startup or exit over this.
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AutosaveInfo))]
internal sealed partial class AutosaveJsonContext : JsonSerializerContext;
