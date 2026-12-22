using Avalonia;
using Avalonia.Controls;
using Track = Avalonia.Controls.Primitives.Track;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.App.Views;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.Ui.Tests;

/// <summary>The sliders of the real views, with the width they have on the screen, moved with the mouse and the keyboard.</summary>
public class SliderTests : UiTest
{
    private static Track TrackOf(ValueSlider slider) => slider.GetVisualDescendants().OfType<Track>().First();

    /// <summary>Where the middle of the handle is for a value.</summary>
    private static Point At(ValueSlider slider, double value, Window window)
    {
        var track = TrackOf(slider);
        var handle = track.Thumb!.Bounds.Width;
        var x = (handle / 2) + ((value - slider.Minimum) / (slider.Maximum - slider.Minimum) * (track.Bounds.Width - handle));
        return track.TranslatePoint(new Point(x, track.Bounds.Height / 2), window)!.Value;
    }

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Settle();
    }

    private static void DoubleClick(Window window, Point at)
    {
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
        }

        Settle();
    }

    /// <summary>Another place, so that the next press does not count as a double click.</summary>
    private static void ForgetClick(Window window)
    {
        window.MouseDown(new Point(3, 3), MouseButton.Right);
        window.MouseUp(new Point(3, 3), MouseButton.Right);
        Settle();
    }

    private void WithTrackVolume(Action<Window, VideoDocument, ValueSlider> test)
    {
        using var services = CreateServices();
        var (window, main) = CreateWindow(services);
        window.Show();
        var document = VideoDocument.CreateBlank("Trip", VideoSettings.Default, "Video 1", "Audio 1");
        main.AddDocument(document);
        Settle();
        test(window, document, Find<ValueSlider>(window, s => s.Name == "VolumeSlider"));
        main.Tabs.RemoveAt(main.Tabs.Count - 1);
        window.Close();
        Settle();
    }

    private static double VolumeOf(VideoDocument document) => document.Tracks.First(t => t.Kind == TrackKind.Audio).Volume;

    [Fact]
    public Task Dragging_the_track_volume_reaches_exactly_100_percent() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        // The bar is much shorter than its 200 values: a pixel is more than two of them.
        Assert.InRange(TrackOf(slider).Bounds.Width, 40, 120);
        foreach (var from in new double[] { 0, 37, 99, 101, 160, 200 })
        {
            for (var miss = -2; miss <= 2; miss++)
            {
                slider.Adjust(from);
                Settle();
                Drag(window, At(slider, from, window), At(slider, 100, window) + new Point(miss, 0));
                Assert.Equal(1.0, VolumeOf(document));
                Assert.Equal(100, slider.Value);
                ForgetClick(window);
            }
        }
    }));

    [Fact]
    public Task Dragging_one_pixel_at_a_time_never_jumps_over_100_percent() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        slider.Adjust(0);
        Settle();
        for (var offset = 0.0; offset < 1; offset += 0.25)
        {
            var (start, end) = (At(slider, 0, window), At(slider, 200, window));
            var seen = new HashSet<double>();
            window.MouseDown(start, MouseButton.Left);
            for (var x = start.X + offset; x <= end.X; x++)
            {
                window.MouseMove(new Point(x, start.Y), RawInputModifiers.LeftMouseButton);
                seen.Add(slider.Value);
            }

            window.MouseMove(start, RawInputModifiers.LeftMouseButton);
            window.MouseUp(start, MouseButton.Left);
            ForgetClick(window);
            Assert.Contains(100, seen);
            Assert.True(seen.Count > 30, "only the normal value holds the handle");
            Assert.All(seen, v => Assert.Equal(Math.Round(v), v));
        }
    }));

    [Fact]
    public Task Each_drag_is_one_undo_step() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        Drag(window, At(slider, 100, window), At(slider, 160, window));
        var first = slider.Value;
        ForgetClick(window);
        Drag(window, At(slider, first, window), At(slider, 40, window));

        Assert.Equal(2, document.History.UndoCount);
        document.History.Undo();
        Settle();
        Assert.Equal(first, slider.Value);
        document.History.Undo();
        Settle();
        Assert.Equal(100, slider.Value);
        Assert.False(document.IsDirty);
    }));

    [Fact]
    public Task A_drag_that_ends_where_it_started_changes_nothing() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        var start = At(slider, 100, window);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(20, 0), RawInputModifiers.LeftMouseButton);
        window.MouseMove(start, RawInputModifiers.LeftMouseButton);
        window.MouseUp(start, MouseButton.Left);
        Settle();

        Assert.Equal((0, false), (document.History.UndoCount, document.IsDirty));
    }));

    [Fact]
    public Task Taking_the_handle_by_its_edge_does_not_move_it() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        slider.Adjust(143);
        Settle();
        var edge = At(slider, 143, window) + new Point(4, 0);
        window.MouseDown(edge, MouseButton.Left);
        window.MouseUp(edge, MouseButton.Left);
        Settle();
        Assert.Equal(143, slider.Value);
    }));

    [Fact]
    public Task A_double_click_goes_back_to_100_percent_in_one_undo_step() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        slider.Adjust(60);
        Settle();
        var steps = document.History.UndoCount;
        DoubleClick(window, At(slider, 170, window));

        Assert.Equal((100, steps + 1), (slider.Value, document.History.UndoCount));
        document.History.Undo();
        Settle();
        Assert.Equal(60, slider.Value);
    }));

    [Fact]
    public Task The_arrow_keys_move_one_percent_and_each_press_is_one_undo_step() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        slider.Focus();
        Press(window, Key.Right, PhysicalKey.ArrowRight);
        Press(window, Key.Right, PhysicalKey.ArrowRight);
        Press(window, Key.Left, PhysicalKey.ArrowLeft);
        Assert.Equal((101, 3), (slider.Value, document.History.UndoCount));

        // Held down, it is one adjustment.
        for (var i = 0; i < 10; i++)
        {
            window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        }

        window.KeyRelease(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Settle();
        Assert.Equal((91, 4), (slider.Value, document.History.UndoCount));
    }));

    [Theory]
    [InlineData("80", 80)]
    [InlineData("125 %", 125)]
    [InlineData("99,6", 100)]
    [InlineData("900", 200)]
    [InlineData("loud", 60)]
    public Task A_click_on_the_number_lets_it_be_typed(string typed, double expected) => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        slider.Adjust(60);
        Settle();
        var steps = document.History.UndoCount;
        var number = Find<ValueText>(window, t => t.Slider == slider);
        Assert.Equal("60 %", number.Text);
        var at = CenterOf(number, window);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle();
        Assert.IsType<TextBox>(number.Child);
        window.KeyTextInput(typed);
        Press(window, Key.Enter, PhysicalKey.Enter);

        Assert.Equal(expected, slider.Value);
        Assert.IsType<TextBlock>(number.Child);
        Assert.Equal(steps + (expected == 60 ? 0 : 1), document.History.UndoCount);
    }));

    [Fact]
    public Task Esc_leaves_the_number_as_it_was() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        var number = Find<ValueText>(window, t => t.Slider == slider);
        window.MouseDown(CenterOf(number, window), MouseButton.Left);
        window.MouseUp(CenterOf(number, window), MouseButton.Left);
        window.KeyTextInput("20");
        Press(window, Key.Escape, PhysicalKey.Escape);
        Assert.Equal((100, 0), (slider.Value, document.History.UndoCount));
    }));

    [Fact]
    public Task The_tooltip_says_how_to_use_it_in_both_languages() => OnUi(() => WithTrackVolume((window, document, slider) =>
    {
        Assert.Contains("back to 100 %", (string)ToolTip.GetTip(slider)!, StringComparison.Ordinal);
        Localizer.Instance.SetLanguage("es");
        Settle();
        Assert.Contains("vuelve a 100 %", (string)ToolTip.GetTip(slider)!, StringComparison.Ordinal);
        Localizer.Instance.SetLanguage("en");
    }));

    [Fact]
    public Task Every_slider_of_the_three_editors_and_the_dialogs_behaves_the_same() => OnUi(() =>
    {
        using var services = CreateServices();
        var (window, main) = CreateWindow(services);
        (window.Width, window.Height) = (1366, 1600);
        window.Show();

        main.AddDocument(RasterDocument.CreateBlank("Photo", 200, 100, "Background", null));
        var tested = CheckAll(window);

        var illustration = (VectorDocumentViewModel)main.AddDocument(VectorDocument.CreateBlank("Poster", new Artboard("Poster", 200, 200), "Layer 1"));
        illustration.SelectedTool = illustration.Tools.First(t => t.Kind == VectorToolKind.Pencil);
        tested += CheckAll(window);

        var video = VideoDocument.CreateBlank("Trip", VideoSettings.Default, "Video 1", "Audio 1");
        var media = new MediaReference(MediaKind.Audio, "voice.wav");
        video.Media.Add(media);
        var audio = video.Tracks.First(t => t.Kind == TrackKind.Audio);
        audio.Clips = [new Clip(Guid.NewGuid(), media.Id, default, default, new Core.Timeline.MediaTime(Core.Timeline.MediaTime.TicksPerSecond))];
        audio.Enhancement = AudioEnhancement.Voice;
        var editor = (VideoDocumentViewModel)main.AddDocument(video);
        editor.ShowEnhancementCommand.Execute(audio);
        tested += CheckAll(window);

        // Opacity, smoothing, volume of the track and the six of "Improve voice".
        Assert.Equal(9, tested);

        foreach (var kind in Enum.GetValues<AdjustmentKind>().Where(k => Adjustments.Parameters(k).Count > 0))
        {
            var dialog = new AdjustmentWindow { DataContext = new AdjustmentViewModel(kind) };
            dialog.Show();
            Assert.Equal(Adjustments.Parameters(kind).Count, CheckAll(dialog));
            dialog.Close();
        }

        var export = new ExportImageViewModel(false, false);
        export.Format = export.Formats.First(f => f.Value == ExportFormat.Jpeg);
        var exportWindow = new ExportImageWindow { DataContext = export };
        exportWindow.Show();
        Assert.Equal(1, CheckAll(exportWindow));
        exportWindow.Close();

        while (main.Documents.Any())
        {
            main.Tabs.Remove(main.Documents.First());
        }

        window.Close();
        Settle();
    });

    private static int CheckAll(Window window)
    {
        Settle();
        var sliders = window.GetVisualDescendants().OfType<ValueSlider>().Where(s => s.IsEffectivelyVisible).ToList();
        foreach (var slider in sliders)
        {
            slider.BringIntoView();
            Settle();
            var name = $"{slider.Name} {slider.Minimum}..{slider.Maximum}";
            foreach (var from in new[] { slider.Minimum, slider.Maximum })
            {
                slider.Adjust(from);
                Settle();
                Drag(window, At(slider, slider.Value, window), At(slider, slider.Normal, window) + new Point(from == slider.Normal ? 0 : 1, 0));
                Assert.True(slider.Value == slider.Normal, $"{name}: dragged from {from} to {slider.Value}");
                ForgetClick(window);
            }

            slider.Adjust(slider.Normal == slider.Maximum ? slider.Minimum : slider.Maximum);
            Settle();
            DoubleClick(window, At(slider, (slider.Minimum + slider.Maximum) / 2, window));
            Assert.True(slider.Value == slider.Normal, $"{name}: double click left it at {slider.Value}");
            ForgetClick(window);

            slider.Focus();
            var up = slider.Normal < slider.Maximum;
            Press(window, up ? Key.Right : Key.Left, up ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft);
            Assert.True(Math.Abs(Math.Abs(slider.Value - slider.Normal) - slider.Step) < 1e-6, $"{name}: an arrow key left it at {slider.Value}");
            slider.Adjust(slider.Normal);
        }

        return sliders.Count;
    }
}
