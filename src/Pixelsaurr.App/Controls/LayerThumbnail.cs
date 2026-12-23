using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.Controls;

/// <summary>The small picture of a layer, with a checkerboard where it has nothing.</summary>
public sealed class LayerThumbnail : Control
{
    private const double Check = 5;
    private static readonly IBrush Light = Brush.Parse("#A4A4A4");
    private static readonly IBrush Dark = Brush.Parse("#828282");

    public static readonly StyledProperty<PixelBuffer?> PictureProperty = AvaloniaProperty.Register<LayerThumbnail, PixelBuffer?>(nameof(Picture));

    private Bitmap? _bitmap;

    static LayerThumbnail() => AffectsRender<LayerThumbnail>(PictureProperty);

    public PixelBuffer? Picture
    {
        get => GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PictureProperty)
        {
            _bitmap?.Dispose();
            _bitmap = Picture is { } picture ? ToBitmap(picture) : null;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (_bitmap is not { } bitmap)
        {
            return;
        }

        var scale = Math.Min(Bounds.Width / bitmap.Size.Width, Bounds.Height / bitmap.Size.Height);
        var size = bitmap.Size * scale;
        var area = new Rect(new Point((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2), size);
        context.FillRectangle(Light, area);
        using (context.PushClip(area))
        {
            for (var y = 0; y * Check < area.Height; y++)
            {
                for (var x = y % 2; x * Check < area.Width; x += 2)
                {
                    context.FillRectangle(Dark, new Rect(area.X + (x * Check), area.Y + (y * Check), Check, Check));
                }
            }
        }

        context.DrawImage(bitmap, area);
    }

    private static Bitmap ToBitmap(PixelBuffer picture)
    {
        var pixels = GCHandle.Alloc(picture.Pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pixels.AddrOfPinnedObject(), new PixelSize(picture.Width, picture.Height), new Avalonia.Vector(96, 96), picture.Stride);
        }
        finally
        {
            pixels.Free();
        }
    }
}
