using Avalonia.Threading;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Keeps the small pictures of the layers panel up to date, in the background and once the changes stop.</summary>
public sealed partial class RasterDocumentViewModel
{
    private const int ThumbnailSide = 72;
    private static readonly TimeSpan ThumbnailDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>Which version of the item each picture shows; a folder is drawn again whenever something changes.</summary>
    private readonly Dictionary<Guid, object> _drawn = [];
    private IDisposable? _thumbnailTimer;
    private Task _drawing = Task.CompletedTask;

    private void ScheduleThumbnails(RasterItem? changed)
    {
        if (changed is not null)
        {
            _drawn.Remove(changed.Id);
        }

        _thumbnailTimer?.Dispose();
        _thumbnailTimer = DispatcherTimer.RunOnce(() => _ = DrawThumbnailsAsync(), ThumbnailDelay);
    }

    /// <summary>Draws the pictures that are out of date.</summary>
    public async Task DrawThumbnailsAsync()
    {
        await _drawing;
        var nodes = _document.Tree.All().Where(n => n.IsFolder || !_drawn.TryGetValue(n.Item.Id, out var version) || version != (object)n.Item).ToList();
        var (width, height) = (_document.Width, _document.Height);
        List<(LayerNode Node, LayerState[] States)> work = [.. nodes.Select(n => (n, n.Item is RasterLayer layer ? [LayerState.Of(layer) with { Opacity = 1, BlendMode = BlendMode.Normal, IsVisible = true }] : LayerState.Of(n.Children)))];
        var drawing = Task.Run(() => work.AsParallel().AsOrdered().Select(w => Thumbnails.Draw(w.States, width, height, ThumbnailSide)).ToList());
        _drawing = drawing;
        List<PixelBuffer> pictures;
        try
        {
            pictures = await drawing;
        }
        catch (AggregateException ex)
        {
            Log.Error("Drawing the layer thumbnails", ex);
            _drawing = Task.CompletedTask;
            return;
        }

        for (var i = 0; i < work.Count; i++)
        {
            var item = work[i].Node.Item;
            if (_rows.TryGetValue(item.Id, out var row) && row.Item == item)
            {
                row.Thumbnail = pictures[i];
                _drawn[item.Id] = item;
            }
        }
    }
}
