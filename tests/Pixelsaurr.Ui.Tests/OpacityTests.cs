using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using PixelRect = Pixelsaurr.Core.Raster.PixelRect;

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
            Assert.True(colors.Max() - colors.Min() <= 1, $"step {step}: {string.Join(' ', colors)}");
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

    [Fact]
    public Task The_tooltip_does_not_open_over_the_picture_during_a_drag() => OnUi(() =>
    {
        using var services = CreateServices();
        var (window, main) = CreateWindow(services);
        window.Show();
        main.AddDocument(RasterDocument.CreateBlank("Test", 400, 300, "Photo", (Below, Below, Below, 255)));
        Settle();
        var slider = Find<ValueSlider>(window, s => s.Name == "OpacitySlider");
        ToolTip.SetShowDelay(slider, 1);
        var middle = slider.TranslatePoint(new Point(slider.Bounds.Width / 2, slider.Bounds.Height / 2), window)!.Value;

        // Without resting on it first, which is when the tooltip would come during the drag.
        window.MouseDown(middle, MouseButton.Left);
        for (var x = 0; x <= 60; x += 10)
        {
            window.MouseMove(middle - new Point(x, 0), RawInputModifiers.LeftMouseButton);
            Assert.False(OpensWithin(slider));
        }

        window.MouseUp(middle, MouseButton.Left);
        window.MouseMove(new Point(1, 1));
        Settle();
        window.MouseMove(middle);
        Assert.True(OpensWithin(slider));

        main.Tabs.RemoveAt(main.Tabs.Count - 1);
        window.Close();
        Settle();
    });

    /// <summary>On a slow computer the tiles are due before the first live picture, and nothing would cover them.</summary>
    [Fact]
    public Task The_tiles_wait_for_the_first_live_picture() => OnUi(() =>
    {
        var document = RasterDocument.CreateBlank("Test", 4000, 3000, "Photo", (Below, Below, Below, 255));
        for (var i = 0; i < 6; i++)
        {
            document.Add(Plain("Drawing", Above));
        }

        using var display = new RasterDisplay(document) { SettleDelay = TimeSpan.Zero };
        display.SetView(new PixelRect(0, 0, 4000, 3000), 0.14);
        display.Cache.WhenIdleAsync(TestContext.Current.CancellationToken).Wait(TestContext.Current.CancellationToken);
        var seen = 0;
        var uncovered = 0;
        display.Cache.TilesReady += (_, _) =>
        {
            Interlocked.Increment(ref seen);
            if (display.Live.IsStarting)
            {
                Interlocked.Increment(ref uncovered);
            }
        };

        document.Layers[1].Opacity = 0.5;
        for (var i = 0; i < 1000 && (seen == 0 || display.Cache.PendingTiles > 0); i++)
        {
            Thread.Sleep(5);
            Settle();
        }

        Assert.NotEqual(0, seen);
        Assert.Equal(0, uncovered);
    });

    /// <summary>What was left to do on the screen is not done on an image that is no longer there.</summary>
    [Fact]
    public Task Closing_an_image_that_is_changing_leaves_nothing_behind() => OnUi(() =>
    {
        var document = RasterDocument.CreateBlank("Test", 600, 400, "Photo", (Below, Below, Below, 255));
        var display = new RasterDisplay(document) { SettleDelay = TimeSpan.Zero };
        display.SetView(new PixelRect(0, 0, 600, 400), 1);
        document.Layers[0].Opacity = 0.5;
        Settle();
        display.Live.WhenIdleAsync().Wait(TestContext.Current.CancellationToken);
        display.Cache.WhenIdleAsync(TestContext.Current.CancellationToken).Wait(TestContext.Current.CancellationToken);
        document.Layers[0].Opacity = 0.4;
        display.RequestRedraw();
        var redrawn = false;
        display.Changed += (_, _) => redrawn = true;

        display.Dispose();
        for (var i = 0; i < 10; i++)
        {
            Thread.Sleep(5);
            Settle();
        }

        Assert.False(redrawn);
    });

    private static bool OpensWithin(ValueSlider slider)
    {
        for (var i = 0; i < 20 && !ToolTip.GetIsOpen(slider); i++)
        {
            Thread.Sleep(10);
            Settle();
        }

        return ToolTip.GetIsOpen(slider);
    }

    private static double Expected(double opacity) => Math.Round((Above * opacity) + (Below * (1 - opacity)), 6);
}
