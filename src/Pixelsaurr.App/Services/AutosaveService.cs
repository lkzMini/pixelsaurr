using Avalonia.Threading;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;

namespace Pixelsaurr.App.Services;

/// <summary>
/// Periodically writes dirty documents to the autosave store. Snapshots are taken on the UI thread;
/// encoding and disk I/O run in the background, so the UI never blocks.
/// </summary>
public sealed class AutosaveService(AppServices services, Func<IEnumerable<Document>> documents) : IDisposable
{
    private readonly Dictionary<Guid, long> _savedVersions = [];
    private readonly HashSet<Guid> _inFlight = [];
    private readonly HashSet<Guid> _forgottenWhileInFlight = [];
    private DispatcherTimer? _timer;

    public void Start(int intervalSeconds)
    {
        _timer?.Stop();
        _timer = null;
        if (intervalSeconds <= 0)
        {
            return;
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(intervalSeconds) };
        _timer.Tick += async (_, _) => await RunOnceAsync();
        _timer.Start();
    }

    /// <summary>Autosaves every dirty document that changed since its last autosave.</summary>
    public async Task RunOnceAsync()
    {
        var pending = documents()
            .Where(d => d.IsDirty && !_inFlight.Contains(d.Id)
                && (!_savedVersions.TryGetValue(d.Id, out var version) || version != d.History.Version))
            .Select(d => (Snapshot: ProjectSerializer.CreateSnapshot(d), d.FilePath))
            .ToList();

        foreach (var (snapshot, originalPath) in pending)
        {
            _inFlight.Add(snapshot.DocumentId);
            try
            {
                await services.Autosave.SaveAsync(services.Serializer, snapshot, originalPath);
                _savedVersions[snapshot.DocumentId] = snapshot.HistoryVersion;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Log.Error($"Autosave of {snapshot.DocumentId}", ex);
            }
            finally
            {
                _inFlight.Remove(snapshot.DocumentId);
                if (_forgottenWhileInFlight.Remove(snapshot.DocumentId))
                {
                    Forget(snapshot.DocumentId);
                }
            }
        }
    }

    /// <summary>Whether this session holds a copy of the document, so an older one can go.</summary>
    public bool Holds(Guid documentId) => _savedVersions.ContainsKey(documentId);

    /// <summary>The document was saved by the user or closed: its autosave is no longer needed.</summary>
    public void Forget(Guid documentId)
    {
        _savedVersions.Remove(documentId);
        if (_inFlight.Contains(documentId))
        {
            _forgottenWhileInFlight.Add(documentId);
            return;
        }

        try
        {
            services.Autosave.Remove(documentId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Removing autosave of {documentId}", ex);
        }
    }

    public void Dispose() => _timer?.Stop();
}
