using System.Runtime.InteropServices;
using Pixelsaurr.Core.Documents;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>Pins a <see cref="PixelBuffer"/> so Skia can read or draw into it without copying.</summary>
public sealed class PinnedPixels : IDisposable
{
    public static readonly SKImageInfo Layout = new(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul);

    private GCHandle _handle;

    public PinnedPixels(PixelBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        Buffer = buffer;
        _handle = GCHandle.Alloc(buffer.Pixels, GCHandleType.Pinned);
        Info = Layout.WithSize(buffer.Width, buffer.Height);
        Pixmap = new SKPixmap(Info, _handle.AddrOfPinnedObject(), buffer.Stride);
    }

    public PixelBuffer Buffer { get; }

    public SKImageInfo Info { get; }

    public SKPixmap Pixmap { get; }

    public IntPtr Address => _handle.AddrOfPinnedObject();

    /// <summary>An image that shares the pinned pixels; it must not outlive this object.</summary>
    public SKImage CreateImage() => SKImage.FromPixels(Pixmap);

    /// <summary>A canvas that draws straight into the buffer.</summary>
    public SKSurface CreateSurface() =>
        SKSurface.Create(Info, Address, Buffer.Stride) ?? throw new InvalidOperationException("Could not wrap the pixel buffer.");

    public void Dispose()
    {
        Pixmap.Dispose();
        if (_handle.IsAllocated)
        {
            _handle.Free();
        }
    }
}
