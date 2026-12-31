using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Settings;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Ui.Tests;

/// <summary>Where the video editor puts its tools in the real window, and how the open tab is told apart.</summary>
public class VideoLayoutTests : UiTest
{
    [Theory]
    [InlineData(1366, 697, "en", 370)]
    [InlineData(1366, 697, "es", 370)]
    [InlineData(1920, 1009, "en", 590)]
    [InlineData(1920, 1009, "es", 590)]
    public Task The_tools_are_in_the_left_column_and_the_viewer_keeps_the_height(int width, int height, string language, int viewerHeight) => OnUi(() =>
    {
        using var services = CreateServices();
        var settings = services.Settings.Clone();
        settings.Language = language;
        services.UpdateSettings(settings);
        var (window, main) = CreateWindow(services);
        (window.Width, window.Height) = (width, height);
        window.Show();
        main.AddDocument(VideoDocument.CreateBlank("Test", VideoSettings.Default, "Video 1", "Audio 1"));
        Settle();

        var column = Find<Grid>(window, g => g.Name == "LeftColumn");
        var tools = Find<ScrollViewer>(window, v => v.Name == "ToolsScroll");
        var buttons = tools.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tool") && b.IsEffectivelyVisible).ToList();
        Assert.True(buttons.Count >= 18, $"{buttons.Count} tools");
        Assert.True(column.Bounds.Height > height * 0.85);
        Assert.True(tools.Bounds.Bottom <= column.Bounds.Height);
        Assert.True(Find<VideoViewer>(window).Bounds.Height >= viewerHeight, $"viewer {Find<VideoViewer>(window).Bounds.Height}");

        // Whatever does not fit is reached by scrolling.
        tools.Offset = new Avalonia.Vector(0, tools.Extent.Height);
        Settle();
        Assert.True(tools.Offset.Y + tools.Viewport.Height >= tools.Extent.Height - 1);
        window.Close();
        Localizer.Instance.SetLanguage("en");
    });

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public Task The_open_tab_is_filled_with_the_accent_color(AppTheme theme) => OnUi(() =>
    {
        using var services = CreateServices();
        var (window, main) = CreateWindow(services);
        ThemeService.Apply(theme);
        window.Show();
        main.AddDocument(VideoDocument.CreateBlank("One", VideoSettings.Default, "Video 1", "Audio 1"));
        main.AddDocument(VideoDocument.CreateBlank("Two", VideoSettings.Default, "Video 1", "Audio 1"));
        Settle();

        var fills = window.GetVisualDescendants().OfType<TabItem>()
            .Select(t => (t.IsSelected, Color: ((ISolidColorBrush)Find<Border>(t, b => b.Name == "PART_LayoutRoot").Background!).Color))
            .ToList();
        var open = Assert.Single(fills, f => f.IsSelected);
        Assert.All(fills.Where(f => !f.IsSelected), f => Assert.NotEqual(open.Color, f.Color));
        Assert.True(open.Color.B > open.Color.R + 100);
        ThemeService.Apply(AppTheme.Dark);
        window.Close();
    });
}
