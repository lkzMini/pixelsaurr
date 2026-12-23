using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>
/// What is on the screen of an image while something changes in all of it (an opacity being dragged, a layer being turned).
/// It is composited at about the size it is seen, all at once, and replaces the picture before in one go: the tiles of
/// <see cref="CompositeTileCache"/> arrive in batches and would show old and new values together (docs/DECISIONS.md D-060).
/// </summary>
public sealed class LiveView : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(object Source, int Factor), (long Version, object Reduced)> _reduced = [];
    private Request? _wanted;
    private Task _work = Task.CompletedTask;
    private bool _isWorking;
    private bool _disposed;
    private SKImage? _image;
    private Request? _shown;
    private (List<Mark[]> Layers, PixelRect Region, int Factor)? _last;
    private Still? _below;
    private Still? _above;

    /// <summary>Several layers in a row that do not change, already together.</summary>
    private sealed record Still(int Count, LayerState Flat);

    /// <summary>What tells whether a layer is the same as in the picture before.</summary>
    private readonly record struct Mark(LayerState State, long Pixels, long Mask);

    private sealed record Request(IReadOnlyList<LayerState> Layers, int Width, int Height, PixelRect Region, int Factor);

    /// <summary>Raised on a worker thread when there is a new picture.</summary>
    public event EventHandler? Ready;

    /// <summary>Raised on a worker thread when a picture could not be made; the one before stays.</summary>
    public event EventHandler<Exception>? Failed;

    public bool IsActive { get; private set; }

    /// <summary>The first picture is being made, and the screen still shows the tiles.</summary>
    public bool IsStarting
    {
        get
        {
            lock (_lock)
            {
                return IsActive && _isWorking && _image is null;
            }
        }
    }

    /// <summary>Asks for a picture of <paramref name="visible"/>. The ones asked for before and not started yet are skipped.</summary>
    public void Show(IReadOnlyList<LayerState> layers, int width, int height, PixelRect visible, double zoom)
    {
        var factor = 1;
        while (factor * 2 * zoom <= 1.2)
        {
            factor *= 2;
        }

        var region = PixelRect.FromEdges(Down(visible.X, factor), Down(visible.Y, factor), -Down(-visible.Right, factor), -Down(-visible.Bottom, factor))
            .Intersect(new PixelRect(0, 0, -Down(-width, factor), -Down(-height, factor)));
        lock (_lock)
        {
            if (_disposed || region.IsEmpty)
            {
                return;
            }

            IsActive = true;
            _wanted = new Request(layers, width, height, region, factor);
            if (_shown is { } shown && (shown.Width, shown.Height) != (width, height))
            {
                ForgetImage();
            }

            if (!_isWorking)
            {
                _isWorking = true;
                _work = Task.Run(Work);
            }
        }
    }

    /// <summary>The picture is no longer needed. What was made for it stays for a while: <see cref="Forget"/> frees it.</summary>
    public void Hide()
    {
        lock (_lock)
        {
            IsActive = false;
            _wanted = null;
            ForgetImage();
        }
    }

    public void Forget()
    {
        lock (_lock)
        {
            if (!IsActive && !_isWorking)
            {
                _reduced.Clear();
                (_last, _below, _above) = (null, null, null);
            }
        }
    }

    /// <summary>Draws the picture on a canvas that maps image pixels; false when there is none.</summary>
    public bool Draw(SKCanvas canvas, SKSamplingOptions sampling)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        lock (_lock)
        {
            if (_image is not { } image || _shown is not { } shown)
            {
                return false;
            }

            canvas.Save();
            canvas.ClipRect(SKRect.Create(shown.Width, shown.Height));
            canvas.DrawImage(image, SKRect.Create(shown.Region.X, shown.Region.Y, shown.Region.Width, shown.Region.Height), sampling);
            canvas.Restore();
            return true;
        }
    }

    /// <summary>Waits until the last picture asked for is ready (tests and benchmarks).</summary>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task work;
            lock (_lock)
            {
                if (!_isWorking)
                {
                    return;
                }

                work = _work;
            }

            await work.ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _wanted = null;
            ForgetImage();
        }
    }

    private void ForgetImage()
    {
        _image?.Dispose();
        (_image, _shown) = (null, null);
    }

    private void Work()
    {
        while (true)
        {
            Request request;
            lock (_lock)
            {
                if (_wanted is not { } wanted)
                {
                    _isWorking = false;
                    return;
                }

                (request, _wanted) = (wanted, null);
            }

            try
            {
                var image = Render(request);
                lock (_lock)
                {
                    if (!IsActive || _disposed)
                    {
                        image.Dispose();
                        continue;
                    }

                    _image?.Dispose();
                    (_image, _shown) = (image, request);
                }

                Ready?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) when (ex is AggregateException or InvalidOperationException or OutOfMemoryException)
            {
                Failed?.Invoke(this, ex);
            }
        }
    }

    private SKImage Render(Request request)
    {
        var used = new HashSet<(object, int)>();
        var rect = new PixelRect(request.Region.X / request.Factor, request.Region.Y / request.Factor, request.Region.Width / request.Factor, request.Region.Height / request.Factor);
        var layers = JoinStill(request, [.. request.Layers.Select(l => Prepare(l, rect, request.Factor, used))], rect);
        foreach (var unused in _reduced.Keys.Where(k => !used.Contains(k)).ToList())
        {
            _reduced.Remove(unused);
        }

        var flat = Compositor.Flatten(layers, rect);
        using var pinned = new PinnedPixels(flat);
        return SKImage.FromPixelCopy(pinned.Pixmap);
    }

    /// <summary>While one layer is dragged, those below it and above it are the same in every picture: they are put together only once.</summary>
    private List<LayerState> JoinStill(Request request, List<LayerState> layers, PixelRect rect)
    {
        List<Mark[]> marks = [.. request.Layers.Select(l => Marks(l).ToArray())];
        var isSame = _last is { } last && last.Region == request.Region && last.Factor == request.Factor && last.Layers.Count == marks.Count;
        var before = isSame ? _last!.Value.Layers : [];
        _last = (marks, request.Region, request.Factor);
        var below = before.Zip(marks).TakeWhile(p => p.First.AsSpan().SequenceEqual(p.Second)).Count();
        var above = before.AsEnumerable().Reverse().Zip(marks.AsEnumerable().Reverse()).Zip(layers.AsEnumerable().Reverse())
            .TakeWhile(p => p.First.First.AsSpan().SequenceEqual(p.First.Second) && FolderState.IsPlain(p.Second)).Count();
        _below = _below?.Count <= below ? _below : null;
        _above = _above?.Count <= above ? _above : null;
        if (below + above > layers.Count)
        {
            // Nothing changed at all, so there is no way to tell which one is being dragged.
            (below, above) = (_below?.Count ?? 0, _above?.Count ?? 0);
        }

        if (_below is null && below > 1)
        {
            _below = Join(layers[..below]);
        }

        if (_above is null && above > 1)
        {
            _above = Join(layers[^above..]);
        }

        return
        [
            .. _below is null ? [] : new[] { _below.Flat },
            .. layers[(_below?.Count ?? 0)..^(_above?.Count ?? 0)],
            .. _above is null ? [] : new[] { _above.Flat },
        ];

        Still Join(List<LayerState> some) => new(some.Count, LayerPieces.Plain(Compositor.Flatten(some, rect), rect.X, rect.Y));
    }

    private static IEnumerable<Mark> Marks(LayerState state)
    {
        var alone = state is FolderState folder ? folder with { Children = [] } : state with { Outside = null };
        var inside = (state as FolderState)?.Children.SelectMany(Marks) ?? [];
        var outside = (state.Outside ?? []).Select(p => new Mark(LayerPieces.Plain(p.Pixels, p.X, p.Y, p.Mask), p.Pixels.Version, p.Mask?.Version ?? 0));
        return inside.Concat(outside).Append(new Mark(alone, state.Pixels.Version, state.Mask?.Version ?? 0));
    }

    /// <summary>The same layer in pixels of the picture, without anything left to turn or scale.</summary>
    private LayerState Prepare(LayerState state, PixelRect rect, int factor, HashSet<(object, int)> used)
    {
        if (state.IsNothing)
        {
            return state;
        }

        if (state is FolderState folder)
        {
            return folder with
            {
                Children = [.. folder.Children.Select(c => Prepare(c, rect, factor, used))],
                Mask = folder.Mask is { } hides ? PrepareMask(hides, ToImage(folder), rect, factor, used) : null,
                OffsetX = folder.Mask is null ? 0 : rect.X,
                OffsetY = folder.Mask is null ? 0 : rect.Y,
                Transform = null,
            };
        }

        if (factor == 1 && state.Transform is null)
        {
            return state;
        }

        var effects = state.Effects?.Scale(1.0 / factor);
        var pieces = state.Effects is null ? [] : state.Outside ?? [];
        if (state.Transform is null && state.OffsetX % factor == 0 && state.OffsetY % factor == 0 && pieces.Count == 0)
        {
            return state with
            {
                Pixels = Reduced(state.Pixels, factor, used),
                Mask = state.Mask is { } mask ? Reduced(mask, factor, used) : null,
                OffsetX = state.OffsetX / factor,
                OffsetY = state.OffsetY / factor,
                Effects = effects,
            };
        }

        var area = effects is null ? rect : rect.Inflate(effects.Reach());
        var drawn = PixelBuffer.Empty(area.Width, area.Height);
        using (var pinned = new PinnedPixels(drawn))
        using (var surface = pinned.CreateSurface())
        {
            var place = ToImage(state);
            foreach (var piece in pieces.Prepend(new LayerPiece(state.Pixels, 0, 0, state.Mask)))
            {
                drawn.MarkPainted(DrawPiece(surface.Canvas, piece, SKMatrix.CreateTranslation(piece.X, piece.Y).PostConcat(place), area, factor, used));
            }

            surface.Flush();
        }

        return state with { Pixels = drawn, Mask = null, OffsetX = area.X, OffsetY = area.Y, Effects = effects, Outside = null, Transform = null };
    }

    private static SKMatrix ToImage(LayerState state)
    {
        var offset = SKMatrix.CreateTranslation(state.OffsetX, state.OffsetY);
        return state.Transform is { } transform ? offset.PostConcat(transform) : offset;
    }

    /// <summary>Draws pixels where <paramref name="place"/> takes them, and says which part of the picture they reach.</summary>
    private PixelRect DrawPiece(SKCanvas canvas, LayerPiece piece, SKMatrix place, PixelRect area, int factor, HashSet<(object, int)> used)
    {
        var (by, matrix) = Nearest(place, area, factor);
        var painted = piece.Pixels.Painted;
        if (painted.IsEmpty)
        {
            return PixelRect.Empty;
        }

        var pixels = Reduced(piece.Pixels, by, used);
        var bounds = matrix.MapRect(SKRect.Create(pixels.Painted.X, pixels.Painted.Y, pixels.Painted.Width, pixels.Painted.Height));
        var reach = PixelRect.Enclosing(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom).Inflate(1).Intersect(new PixelRect(0, 0, area.Width, area.Height));
        if (reach.IsEmpty)
        {
            return reach;
        }

        var part = SKRect.Create(pixels.Painted.X, pixels.Painted.Y, pixels.Painted.Width, pixels.Painted.Height);
        using var pinned = new PinnedPixels(pixels);
        using var image = pinned.CreateImage();
        canvas.Save();
        canvas.Concat(matrix);
        if (piece.Mask is null)
        {
            canvas.DrawImage(image, part, part, new SKSamplingOptions(SKFilterMode.Linear));
        }
        else
        {
            var mask = Reduced(piece.Mask, by, used);
            canvas.SaveLayer(part, null);
            canvas.DrawImage(image, part, part, new SKSamplingOptions(SKFilterMode.Linear));
            using var paint = new SKPaint { BlendMode = SKBlendMode.DstIn };
            DrawMask(canvas, mask, part, paint);
            canvas.Restore();
        }

        canvas.Restore();
        return reach;
    }

    private LayerMask PrepareMask(LayerMask mask, SKMatrix place, PixelRect rect, int factor, HashSet<(object, int)> used)
    {
        var (by, matrix) = Nearest(place, rect, factor);
        var small = Reduced(mask, by, used);
        using var bitmap = new SKBitmap(new SKImageInfo(rect.Width, rect.Height, SKColorType.Alpha8, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White.WithAlpha(mask.Around));
            canvas.Concat(matrix);
            using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
            DrawMask(canvas, small, SKRect.Create(small.Width, small.Height), paint);
        }

        var coverage = new byte[rect.Width * rect.Height];
        for (var y = 0; y < rect.Height; y++)
        {
            bitmap.GetPixelSpan().Slice(y * bitmap.RowBytes, rect.Width).CopyTo(coverage.AsSpan(y * rect.Width));
        }

        return new LayerMask(rect.Width, rect.Height, coverage) { Around = mask.Around };
    }

    private static unsafe void DrawMask(SKCanvas canvas, LayerMask mask, SKRect part, SKPaint paint)
    {
        fixed (byte* coverage = mask.Coverage)
        {
            using var image = SKImage.FromPixels(new SKImageInfo(mask.Width, mask.Height, SKColorType.Alpha8, SKAlphaType.Premul), (IntPtr)coverage, mask.Width);
            canvas.DrawImage(image, part, part, new SKSamplingOptions(SKFilterMode.Linear), paint);
            canvas.Flush();
        }
    }

    /// <summary>How much smaller to take the pixels before drawing them, and where they go then.</summary>
    private static (int By, SKMatrix Matrix) Nearest(SKMatrix place, PixelRect area, int factor)
    {
        var scale = Math.Sqrt(Math.Abs(((double)place.ScaleX * place.ScaleY) - ((double)place.SkewX * place.SkewY))) / factor;
        var by = 1;
        while (by * 2 * scale <= 1.2 && by < 1 << 12)
        {
            by *= 2;
        }

        return (by, SKMatrix.CreateScale(by, by).PostConcat(place).PostConcat(SKMatrix.CreateScale(1f / factor, 1f / factor)).PostConcat(SKMatrix.CreateTranslation(-area.X, -area.Y)));
    }

    private PixelBuffer Reduced(PixelBuffer pixels, int factor, HashSet<(object, int)> used) =>
        factor == 1 ? pixels : Reduced(pixels, pixels.Version, factor, used, () => Reduction.Of(pixels, factor));

    private LayerMask Reduced(LayerMask mask, int factor, HashSet<(object, int)> used) =>
        factor == 1 ? mask : Reduced(mask, mask.Version, factor, used, () => Reduction.Of(mask, factor));

    private T Reduced<T>(T source, long version, int factor, HashSet<(object, int)> used, Func<T> make)
        where T : class
    {
        used.Add((source, factor));
        if (_reduced.TryGetValue((source, factor), out var known) && known.Version == version)
        {
            return (T)known.Reduced;
        }

        var reduced = make();
        _reduced[(source, factor)] = (version, reduced);
        return reduced;
    }

    private static int Down(int value, int factor) => (int)Math.Floor((double)value / factor) * factor;
}
