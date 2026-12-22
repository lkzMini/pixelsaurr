using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.Services;

/// <summary>The system clipboard, for pictures. Remembers what Pixelsaurr put there while it is still there.</summary>
public sealed class ClipboardService(Func<IClipboard?> clipboard)
{
    private ClipboardContent? _content;
    private DataTransfer? _transfer;

    public async Task SetAsync(ClipboardContent content)
    {
        (_content, _transfer) = (content, null);
        if (clipboard() is not { } system || content.Picture is not { } picture)
        {
            return;
        }

        try
        {
            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.SetBitmap(ToBitmap(picture));
            transfer.Add(item);
            await system.SetDataAsync(transfer);
            _transfer = transfer;
        }
        catch (Exception e) when (e is COMException or TimeoutException or InvalidOperationException)
        {
            Log.Error("Copying to the clipboard", e);
        }
    }

    public async Task<ClipboardContent?> GetAsync()
    {
        if (clipboard() is not { } system)
        {
            return _content;
        }

        try
        {
            // Without a transfer, the last copy never reached the system and lives only here.
            if (_content is not null && (_transfer is null || ReferenceEquals(await system.TryGetInProcessDataAsync(), _transfer)))
            {
                return _content;
            }

            using var bitmap = await system.TryGetBitmapAsync();
            return bitmap is null ? null : new ClipboardContent(ToPixels(bitmap));
        }
        catch (Exception e) when (e is COMException or TimeoutException or InvalidOperationException or ArgumentException)
        {
            Log.Error("Reading the clipboard", e);
            return null;
        }
    }

    public static Bitmap ToBitmap(PixelBuffer pixels)
    {
        var handle = GCHandle.Alloc(pixels.Pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, handle.AddrOfPinnedObject(), new PixelSize(pixels.Width, pixels.Height), new Avalonia.Vector(96, 96), pixels.Stride);
        }
        finally
        {
            handle.Free();
        }
    }

    public static PixelBuffer ToPixels(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var pixels = new PixelBuffer(size.Width, size.Height);
        using var target = new RenderTargetBitmap(size);
        using (var context = target.CreateDrawingContext())
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), new Rect(target.Size));
        }

        var handle = GCHandle.Alloc(pixels.Pixels, GCHandleType.Pinned);
        try
        {
            target.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), pixels.Pixels.Length, pixels.Stride);
        }
        finally
        {
            handle.Free();
        }

        return pixels;
    }
}
