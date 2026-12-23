using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Ui.Tests;

/// <summary>What the canvas of the real window shows while the opacity slider is dragged.</summary>
public class OpacityTests : UiTest
{
    private const byte Below = 40;
    private const byte Above = 240;

    private static RasterLayer Plain(string name, byte value)
    {
        var pixels = new PixelBuffer(4000, 3000);
        pixels.Fill(value, value, value, 255);
        return new RasterLayer(name, pixels);
    }

    /// <summary>The red of a few points all over the picture.</summary>
    private static List<int> Colors(Window window, RasterCanvas canvas, RasterDocument document)
    {
        using var frame = window.CaptureRenderedFrame()!;
        using var pixels = frame.Lock();
        return [.. from x in Enumerable.Range(1, 9)
                   from y in Enumerable.Range(1, 7)
                   let screen = canvas.Viewport!.ToScreen(document.Width * x / 10.0, document.Height * y / 8.0)
                   let at = canvas.TranslatePoint(new Point(screen.X, screen.Y), window)!.Value
                   select (int)Marshal.ReadByte(pixels.Address, ((int)at.Y * pixels.RowBytes) + ((int)at.X * 4) + 2)];
    }

    [Fact]
    public Task The_whole_picture_changes_at_once_while_the_slider_is_dragged() => OnUi(() =>
    {
        using var services = CreateServices();
        var (window, main) = CreateWindow(services);
        window.Show();
        var document = RasterDocument.CreateBlank("Test", 4000, 3000, "Photo", (Below, Below, Below, 255));
        document.Layers[0].IsLocked = true;
        document.Add(Plain("Drawing", Above));
        main.AddDocument(document);
        var raster = (RasterDocumentViewModel)main.ActiveDocument!;
        Settle();
        var canvas = Find<RasterCanvas>(window);
        var slider = Find<ValueSlider>(window, s => s.Name == "OpacitySlider");
        var (left, right) = (slider.TranslatePoint(new Point(4, slider.Bounds.Height / 2), window)!.Value, slider.TranslatePoint(new Point(slider.Bounds.Width - 4, slider.Bounds.Height / 2), window)!.Value);

        window.MouseDown(right, MouseButton.Left);
        for (var step = 0; step <= 40; step++)
        {
            window.MouseMove(right + ((left - right) * (step / 40.0)), RawInputModifiers.LeftMouseButton);
            Settle();
            if (step % 8 == 0)
            {
                raster.Display.Live.WhenIdleAsync().Wait(TestContext.Current.CancellationToken);
                Settle();
            }

            var colors = Colors(window, canvas, document);
            Assert.InRange(colors.Max() - colors.Min(), 0, 1);
            if (step % 8 == 0)
            {
                Assert.InRange(colors[0], Expected(document.Layers[1].Opacity) - 1, Expected(document.Layers[1].Opacity) + 1);
            }
        }

        window.MouseUp(left, MouseButton.Left);
        main.Tabs.RemoveAt(main.Tabs.Count - 1);
        window.Close();
        Settle();
    });

    private static double Expected(double opacity) => (Above * opacity) + (Below * (1 - opacity));
}
