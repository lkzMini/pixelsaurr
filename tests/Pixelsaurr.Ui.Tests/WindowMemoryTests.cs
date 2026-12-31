using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.Views;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.Ui.Tests;

public class WindowMemoryTests : UiTest
{
    private static (MainWindow Window, App.ViewModels.MainWindowViewModel Main) Open(AppServices services)
    {
        var (window, main) = CreateWindow(services);
        _ = new WindowMemory(window, () => services.Settings);
        window.Show();
        Settle();
        return (window, main);
    }

    private static void Close(Window window, AppServices services)
    {
        window.Close();
        Settle();
        services.SaveSettings();
        services.Dispose();
    }

    [Fact]
    public Task It_opens_with_the_size_and_place_it_was_closed_with() => OnUi(() =>
    {
        var services = CreateServices();
        var (window, _) = Open(services);
        (window.Width, window.Height) = (1000, 640);
        window.Position = new PixelPoint(120, 90);
        Settle();
        Close(window, services);

        services = CreateServices();
        (window, _) = Open(services);
        Assert.Equal(new Size(1000, 640), window.ClientSize);
        Assert.Equal(new PixelPoint(120, 90), window.Position);
        Assert.Equal(WindowState.Normal, window.WindowState);
        Close(window, services);
    });

    [Fact]
    public Task A_maximized_window_opens_maximized_and_goes_back_to_its_previous_size() => OnUi(() =>
    {
        var services = CreateServices();
        services.Settings.Window = new WindowPlacement(100, 80, 950, 600, IsMaximized: true);
        var (window, _) = Open(services);
        Assert.Equal(WindowState.Maximized, window.WindowState);
        Close(window, services);

        services = CreateServices();
        Assert.Equal(new WindowPlacement(100, 80, 950, 600, IsMaximized: true), services.Settings.Window);
        (window, _) = Open(services);
        window.WindowState = WindowState.Normal;
        Settle();
        Assert.Equal(new Size(950, 600), window.ClientSize);
        Assert.Equal(new PixelPoint(100, 80), window.Position);
        Close(window, services);
        Assert.False(services.Settings.Window!.IsMaximized);
    });

    [Fact]
    public Task A_minimized_window_does_not_open_minimized_nor_lose_its_size() => OnUi(() =>
    {
        var services = CreateServices();
        services.Settings.Window = new WindowPlacement(100, 80, 950, 600, IsMaximized: false);
        var (window, _) = Open(services);
        window.WindowState = WindowState.Minimized;
        Settle();
        Close(window, services);
        Assert.Equal(new WindowPlacement(100, 80, 950, 600, IsMaximized: false), services.Settings.Window);
    });

    [Fact]
    public Task Panels_come_back_with_the_width_they_were_given() => OnUi(() =>
    {
        var services = CreateServices();
        var (window, main) = Open(services);
        main.AddDocument(RasterDocument.CreateBlank("Photo", 200, 100, "Background", null));
        Settle();
        var view = Find<RasterEditorView>(window);
        var before = view.Panels.ColumnDefinitions[3].ActualWidth;
        var handle = CenterOf(Find<GridSplitter>(view), window);
        Drag(window, handle, handle - new Point(60, 0));
        Assert.Equal(before + 60, view.Panels.ColumnDefinitions[3].ActualWidth, 1.0);
        main.Tabs.RemoveAt(main.Tabs.Count - 1);
        Close(window, services);

        services = CreateServices();
        (window, main) = Open(services);
        main.AddDocument(RasterDocument.CreateBlank("Another", 200, 100, "Background", null));
        Settle();
        Assert.Equal(before + 60, Find<RasterEditorView>(window).Panels.ColumnDefinitions[3].ActualWidth, 1.0);
        main.Tabs.RemoveAt(main.Tabs.Count - 1);
        Close(window, services);
    });

    [Fact]
    public Task The_three_panels_of_the_video_editor_come_back_and_make_room_in_a_small_window() => OnUi(() =>
    {
        var services = CreateServices();
        services.Settings.Window = new WindowPlacement(0, 0, 1500, 900, IsMaximized: false);
        var (window, main) = Open(services);
        main.AddDocument(VideoDocument.CreateBlank("Trip", VideoSettings.Default, "Video 1", "Audio 1"));
        Settle();
        var view = Find<VideoEditorView>(window);
        var library = CenterOf(Find<GridSplitter>(view.Columns, s => s.GetVisualParent() == view.Columns), window);
        Drag(window, library, library + new Point(150, 0));
        var timeline = CenterOf(Find<GridSplitter>(view.Panels, s => s.ResizeDirection == GridResizeDirection.Rows), window);
        Drag(window, timeline, timeline - new Point(0, 80));
        var (width, height) = (view.Columns.ColumnDefinitions[0].ActualWidth, view.Panels.RowDefinitions[2].ActualHeight);
        Assert.Equal(454, width, 1.0);
        main.Tabs.RemoveAt(main.Tabs.Count - 1);
        Close(window, services);

        services = CreateServices();
        (window, main) = Open(services);
        main.AddDocument(VideoDocument.CreateBlank("Another", VideoSettings.Default, "Video 1", "Audio 1"));
        Settle();
        view = Find<VideoEditorView>(window);
        Assert.Equal(width, view.Columns.ColumnDefinitions[0].ActualWidth, 1.0);
        Assert.Equal(height, view.Panels.RowDefinitions[2].ActualHeight, 1.5);

        window.Width = 860;
        Settle();
        Assert.True(view.TopPanels.ColumnDefinitions[0].ActualWidth >= 320);
        Assert.Equal(852, view.Columns.ColumnDefinitions[0].ActualWidth + view.TopPanels.ColumnDefinitions.Sum(c => c.ActualWidth) - 4, 1.5);
        window.Width = 1500;
        Settle();
        Assert.Equal(width, view.Columns.ColumnDefinitions[0].ActualWidth, 1.0);
        main.Tabs.RemoveAt(main.Tabs.Count - 1);
        Close(window, services);
    });
}
