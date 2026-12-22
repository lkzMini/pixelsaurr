using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.Core.Tests;

public class WindowPlacementTests
{
    private static readonly ScreenArea Main = new(new PixelRect(0, 0, 1920, 1040), 1, true);
    private static readonly ScreenArea Second = new(new PixelRect(1920, 0, 2560, 1400), 1, false);

    private static WindowPlacement Fit(WindowPlacement placement, params ScreenArea[] screens) => placement.FitTo(screens, 800, 500);

    /// <summary>All of the window, title bar included, is on the screen.</summary>
    private static void AssertVisible(WindowPlacement p, ScreenArea screen)
    {
        var area = screen.WorkingArea;
        Assert.True(p.X >= area.X && p.Y >= area.Y, $"{p}");
        Assert.True(p.X + (p.Width * screen.Scaling) <= area.Right + 1, $"{p}");
        Assert.True(p.Y + ((p.Height + 32) * screen.Scaling) <= area.Bottom + 1, $"{p}");
    }

    [Theory]
    [InlineData(100, 50, 1000, 700)]
    [InlineData(-8, 0, 960, 1008)]
    [InlineData(2500, 100, 1200, 800)]
    [InlineData(1500, 100, 1200, 800)]
    public void A_window_that_can_be_seen_stays_where_it_was(int x, int y, double width, double height)
    {
        var placement = new WindowPlacement(x, y, width, height, true);

        Assert.Equal(placement, Fit(placement, Main, Second));
    }

    [Fact]
    public void Without_the_monitor_it_was_on_it_opens_in_the_middle_of_the_main_one()
    {
        var fitted = Fit(new WindowPlacement(2500, 100, 1200, 800, true), Second with { WorkingArea = new PixelRect(-2560, 0, 2560, 1400) }, Main);

        Assert.Equal((1200, 800, true), (fitted.Width, fitted.Height, fitted.IsMaximized));
        Assert.Equal((360, 104), (fitted.X, fitted.Y));
    }

    [Fact]
    public void With_a_smaller_resolution_it_shrinks_and_moves_inside()
    {
        var small = new ScreenArea(new PixelRect(0, 0, 1366, 728), 1, true);
        var fitted = Fit(new WindowPlacement(700, 300, 1200, 800, false), small);

        AssertVisible(fitted, small);
        Assert.Equal((1200, 696), (fitted.Width, fitted.Height));
    }

    [Fact]
    public void With_a_larger_scale_it_still_fits()
    {
        var scaled = Main with { Scaling = 1.5 };
        var fitted = Fit(new WindowPlacement(300, 100, 1500, 900, false), scaled);

        AssertVisible(fitted, scaled);
    }

    [Fact]
    public void Hanging_out_of_the_screen_it_is_moved_back_with_its_size()
    {
        var fitted = Fit(new WindowPlacement(1700, 900, 1000, 700, false), Main);

        AssertVisible(fitted, Main);
        Assert.Equal((1000, 700), (fitted.Width, fitted.Height));
    }

    [Fact]
    public void Settings_keep_the_window_and_the_panels_and_drop_nonsense()
    {
        var folder = Directory.CreateTempSubdirectory("pixelsaurr-settings-").FullName;
        try
        {
            var store = new SettingsStore(Path.Combine(folder, "settings.json"));
            store.Save(new AppSettings { Window = new WindowPlacement(-5, 10, 900.5, 600, true), PanelSizes = { ["image.right"] = 300, ["video.library"] = -4 } });
            var loaded = store.Load().Settings;
            Assert.Equal(new WindowPlacement(-5, 10, 900.5, 600, true), loaded.Window);
            Assert.Equal(new Dictionary<string, double> { ["image.right"] = 300 }, loaded.PanelSizes);

            store.Save(new AppSettings { Window = new WindowPlacement(0, 0, 0, 600, false) });
            Assert.Null(store.Load().Settings.Window);

            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "language": "es" }""");
            loaded = store.Load().Settings;
            Assert.Equal(("es", null, 0), (loaded.Language, loaded.Window, loaded.PanelSizes.Count));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
