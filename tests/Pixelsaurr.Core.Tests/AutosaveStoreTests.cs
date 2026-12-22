using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;

namespace Pixelsaurr.Core.Tests;

public sealed class AutosaveStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ProjectSerializer _serializer = new(new RawCodec(), "test");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Live_session_is_not_recoverable_but_crashed_one_is()
    {
        var crashed = new AutosaveStore(_temp.Path);
        var document = RasterDocument.CreateBlank("Unsaved", 2, 2, "Background", null);
        await crashed.SaveAsync(_serializer, ProjectSerializer.CreateSnapshot(document), "/home/u/photo.pixelsaurr", TestContext.Current.CancellationToken);

        using var current = new AutosaveStore(_temp.Path);
        Assert.Empty(current.FindRecoverable());

        SimulateCrash(crashed);
        var recoverable = Assert.Single(current.FindRecoverable());

        Assert.Equal(document.Id, recoverable.Info.DocumentId);
        Assert.Equal("Unsaved", recoverable.Info.Title);
        Assert.Equal("/home/u/photo.pixelsaurr", recoverable.Info.OriginalPath);
        Assert.Equal(DocumentKind.Raster, recoverable.Info.Kind);
        var recovered = _serializer.Load(recoverable.ProjectFile, _temp.File("embedded"));
        Assert.Equal(document.Id, recovered.Id);
    }

    [Fact]
    public async Task Clean_exit_leaves_nothing_to_recover()
    {
        using (var store = new AutosaveStore(_temp.Path))
        {
            await store.SaveAsync(_serializer, ProjectSerializer.CreateSnapshot(new VectorDocument("V", Artboard.Presets[0])), null, TestContext.Current.CancellationToken);
        }

        using var next = new AutosaveStore(_temp.Path);
        Assert.Empty(next.FindRecoverable());
        Assert.Single(Directory.GetDirectories(_temp.Path));
    }

    [Fact]
    public async Task Removed_document_is_not_recoverable()
    {
        var crashed = new AutosaveStore(_temp.Path);
        var kept = new VectorDocument("Kept", Artboard.Presets[0]);
        var saved = new VectorDocument("Saved", Artboard.Presets[0]);
        await crashed.SaveAsync(_serializer, ProjectSerializer.CreateSnapshot(kept), null, TestContext.Current.CancellationToken);
        await crashed.SaveAsync(_serializer, ProjectSerializer.CreateSnapshot(saved), null, TestContext.Current.CancellationToken);
        crashed.Remove(saved.Id);
        SimulateCrash(crashed);

        using var current = new AutosaveStore(_temp.Path);

        Assert.Equal("Kept", Assert.Single(current.FindRecoverable()).Info.Title);
    }

    [Fact]
    public async Task Discard_deletes_files_and_empty_session()
    {
        var crashed = new AutosaveStore(_temp.Path);
        await crashed.SaveAsync(_serializer, ProjectSerializer.CreateSnapshot(new VectorDocument("V", Artboard.Presets[0])), null, TestContext.Current.CancellationToken);
        SimulateCrash(crashed);
        using var current = new AutosaveStore(_temp.Path);
        var recoverable = Assert.Single(current.FindRecoverable());

        AutosaveStore.Discard(recoverable);

        Assert.Empty(current.FindRecoverable());
        Assert.False(Directory.Exists(recoverable.SessionDirectory));
    }

    [Fact]
    public async Task Autosave_overwrites_previous_version_of_same_document()
    {
        using var store = new AutosaveStore(_temp.Path);
        var document = new VectorDocument("V1", Artboard.Presets[0]);
        await store.SaveAsync(_serializer, ProjectSerializer.CreateSnapshot(document), null, TestContext.Current.CancellationToken);
        document.Title = "V2";
        await store.SaveAsync(_serializer, ProjectSerializer.CreateSnapshot(document), null, TestContext.Current.CancellationToken);

        var files = Directory.GetFiles(store.SessionDirectory, "*" + ProjectFormat.Extension);
        Assert.Equal("V2", _serializer.Load(Assert.Single(files), _temp.Path).Title);
    }

    /// <summary>A crash releases the lock without deleting the session folder.</summary>
    private static void SimulateCrash(AutosaveStore store)
    {
        var lockField = typeof(AutosaveStore).GetField("_lock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        ((FileStream)lockField.GetValue(store)!).Dispose();
    }
}
