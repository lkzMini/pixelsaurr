using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.Views;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

/// <summary>The canvas with a drawing at five opacities over a photo, with the colour it should have and the one that is seen.</summary>
internal static class OpacityShot
{
    private const int ShotWidth = 520;
    private const int ShotHeight = 400;
    private const int Caption = 64;

    public static void Run(string photo, string output)
    {
        double[] levels = [0, 0.25, 0.5, 0.75, 1];
        using var sheet = new SKBitmap(ShotWidth * levels.Length, ShotHeight + Caption);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(30, 30, 30));
        using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI"), 19);
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        for (var i = 0; i < levels.Length; i++)
        {
            using var shot = Shoot(photo, levels[i], out var expected, out var seen);
            canvas.DrawBitmap(shot, i * ShotWidth, 0);
            canvas.DrawText($"{levels[i] * 100:0} %", (i * ShotWidth) + 14, ShotHeight + 26, font, white);
            canvas.DrawText($"calculated {Text(expected)}   on screen {Text(seen)}", (i * ShotWidth) + 14, ShotHeight + 50, font, white);
            Console.WriteLine($"{levels[i]:P0}: calculated {Text(expected)}, on screen {Text(seen)}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var file = File.Create(output);
        sheet.Encode(file, SKEncodedImageFormat.Png, 100);
    }

    private static string Text(SKColor color) => $"{color.Red}, {color.Green}, {color.Blue}";

    private static SKBitmap Shoot(string photo, double opacity, out SKColor expected, out SKColor seen)
    {
        var document = ImageImporter.Import(photo).ToDocument("Opacity", "Photo");
        var drawing = new RasterLayer("Drawing", PixelBuffer.Empty(document.Width, document.Height)) { Opacity = 0.01 };
        using (var pinned = new PinnedPixels(drawing.Pixels))
        using (var surface = pinned.CreateSurface())
        using (var paint = new SKPaint { Color = new SKColor(255, 210, 0), IsAntialias = true })
        {
            surface.Canvas.DrawCircle(document.Width / 2f, document.Height / 2f, document.Height * 0.36f, paint);
            surface.Flush();
        }

        drawing.Pixels.MarkPainted(document.Grid.Bounds);
        document.Add(drawing);
        var editor = new RasterDocumentViewModel(document, Path.GetTempPath(), new DialogService(new Window()));
        var view = new RasterCanvas { Display = editor.Display, Viewport = editor.Viewport };
        var window = new Window { Width = ShotWidth, Height = ShotHeight, Content = view };
        window.Show();
        Settle();

        // Like dragging the slider: what is captured is the picture seen during the drag, not the one at rest.
        for (var value = 0.0; value < opacity; value += 0.05)
        {
            drawing.Opacity = value;
            Settle();
        }

        drawing.Opacity = opacity;
        Settle();
        editor.Display.Live.WhenIdleAsync().GetAwaiter().GetResult();
        Settle();

        var probe = new Pixelsaurr.Core.Raster.PixelRect(document.Width / 2, (document.Height / 2) + (document.Height / 5), 1, 1);
        var right = Compositor.Flatten(LayerState.Of(document.Tree), probe).Pixels;
        expected = new SKColor(right[2], right[1], right[0]);
        using var frame = window.CaptureRenderedFrame()!;
        using var pixels = frame.Lock();
        var result = new SKBitmap(new SKImageInfo(pixels.Size.Width, pixels.Size.Height, pixels.Format == Avalonia.Platform.PixelFormat.Rgba8888 ? SKColorType.Rgba8888 : SKColorType.Bgra8888, SKAlphaType.Opaque));
        for (var y = 0; y < result.Height; y++)
        {
            var row = new byte[result.RowBytes];
            Marshal.Copy(pixels.Address + (y * pixels.RowBytes), row, 0, row.Length);
            row.CopyTo(result.GetPixelSpan()[(y * result.RowBytes)..]);
        }

        var at = editor.Viewport.ToScreen(probe.X, probe.Y);
        seen = result.GetPixel((int)at.X, (int)at.Y);
        window.Close();
        editor.Close();
        return result;
    }

    private static void Settle()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }
}
