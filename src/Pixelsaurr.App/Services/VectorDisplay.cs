using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.Services;

/// <summary>
/// What the vector canvas draws, recorded on the UI thread as immutable <see cref="SKPicture"/>s that the render
/// thread only replays: one picture of the still scene, re-recorded when the scene changes, and one of the nodes
/// being dragged, re-recorded on every pointer move, so a drag never redraws the other objects.
/// Replaced pictures are left to the finalizer: the render thread may still be replaying them.
/// </summary>
public sealed class VectorDisplay
{
    private SKPicture? _still;
    private SKPicture? _live;
    private IReadOnlySet<VectorNode>? _liveNodes;

    public VectorDisplay(VectorDocument document)
    {
        Document = document;
        document.SceneChanged += (_, _) => Invalidate();
    }

    public VectorDocument Document { get; }

    public Viewport Viewport { get; } = new();

    public event EventHandler? Changed;

    /// <summary>Size of the canvas control in screen pixels (set by the canvas).</summary>
    public (double Width, double Height) ViewSize { get; set; }

    public bool ShowGrid { get; set; }

    public double GridSize { get; set; } = 10;

    public Rect2 Cull => new Rect2(0, 0, Document.Artboard.Width, Document.Artboard.Height).Inflate(100_000);

    public void Invalidate()
    {
        _still = null;
        _live = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Only the dragged nodes changed (their picture is re-recorded, the rest is replayed as is).</summary>
    public void InvalidateLive()
    {
        _live = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Nodes drawn on their own layer while a drag lasts; null when the drag ends.</summary>
    public void SetLive(IReadOnlySet<VectorNode>? nodes)
    {
        _liveNodes = nodes is { Count: > 0 } ? nodes : null;
        Invalidate();
    }

    public void RequestRedraw() => Changed?.Invoke(this, EventArgs.Empty);

    public (SKPicture Still, SKPicture? Live) Pictures()
    {
        _still ??= new SceneRenderer(Document) { Excluded = _liveNodes }.Record(Cull);
        if (_liveNodes is not null)
        {
            _live ??= new SceneRenderer(Document) { Only = _liveNodes }.Record(Cull);
        }

        return (_still, _live);
    }
}
