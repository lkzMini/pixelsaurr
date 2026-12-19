using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Lienzo.App.ViewModels;

namespace Lienzo.App.Controls;

/// <summary>Shows the preview frame inside the project's frame (letterboxed), black when no clip covers the playhead.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The bitmap is disposed when the control leaves the visual tree.")]
public sealed class VideoViewer : Control
{
    public static readonly StyledProperty<VideoDocumentViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<VideoViewer, VideoDocumentViewModel?>(nameof(ViewModel));

    private WriteableBitmap? _bitmap;

    static VideoViewer()
    {
        AffectsRender<VideoViewer>(ViewModelProperty);
    }

    public VideoDocumentViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ViewModelProperty)
        {
            return;
        }

        if (change.GetOldValue<VideoDocumentViewModel?>() is { } old)
        {
            old.FrameChanged -= OnFrameChanged;
        }

        if (change.GetNewValue<VideoDocumentViewModel?>() is { } viewModel)
        {
            viewModel.FrameChanged += OnFrameChanged;
            OnFrameChanged(viewModel, EventArgs.Empty);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (ViewModel is { } viewModel)
        {
            viewModel.FrameChanged -= OnFrameChanged;
        }

        _bitmap?.Dispose();
        _bitmap = null;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(24, 24, 26)), bounds);
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var settings = viewModel.Project.Settings;
        var frame = Fit(bounds.Deflate(8), settings.Width, settings.Height);
        context.FillRectangle(Brushes.Black, frame);
        if (_bitmap is { } bitmap)
        {
            var target = Fit(frame, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
            {
                context.DrawImage(bitmap, new Rect(bitmap.Size), target);
            }
        }
    }

    private static Rect Fit(Rect box, double width, double height)
    {
        if (width <= 0 || height <= 0 || box.Width <= 0 || box.Height <= 0)
        {
            return box;
        }

        var scale = Math.Min(box.Width / width, box.Height / height);
        var size = new Size(width * scale, height * scale);
        return new Rect(box.X + (box.Width - size.Width) / 2, box.Y + (box.Height - size.Height) / 2, size.Width, size.Height);
    }

    private void OnFrameChanged(object? sender, EventArgs e)
    {
        var frame = (sender as VideoDocumentViewModel)?.LatestFrame?.Frame;
        if (frame is null)
        {
            _bitmap?.Dispose();
            _bitmap = null;
        }
        else
        {
            if (_bitmap is null || _bitmap.PixelSize.Width != frame.Width || _bitmap.PixelSize.Height != frame.Height)
            {
                _bitmap?.Dispose();
                _bitmap = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            }

            using var locked = _bitmap.Lock();
            var rowBytes = frame.Width * 4;
            for (var y = 0; y < frame.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(frame.Pixels, y * frame.Stride, locked.Address + y * locked.RowBytes, rowBytes);
            }
        }

        InvalidateVisual();
    }
}
