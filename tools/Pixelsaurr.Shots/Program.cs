using Pixelsaurr.Core.Timeline;
using Pixelsaurr.App.Controls;
using Avalonia.Input;
// Renders every screen of the app without a display, to review the visual design:
//   dotnet run -c Release --project tools/Pixelsaurr.Shots -- <output folder> [dark-en | dark-es | light-en | light-es] [image] [photo to edit]
//   dotnet run -c Release --project tools/Pixelsaurr.Shots -- <output folder> opacity     a layer at five opacities, measured
//   dotnet run -c Release --project tools/Pixelsaurr.Shots -- <output folder> dark-es layers     only the screens with several layers
//   dotnet run -c Release --project tools/Pixelsaurr.Shots -- <output folder> dark-es editor     only the video editor, at two screen sizes
// Each theme and language gets its own folder, plus a contact sheet per variant in <output folder>/sheets.
// Needs ffmpeg in PATH (sample media) and never opens an audio device.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.App.Views;
using Pixelsaurr.Core;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Settings;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Imaging;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Export;
using Pixelsaurr.Media.FFmpeg;
using SkiaSharp;

var output = Path.GetFullPath(args.Length > 0 ? args[0] : "shots");
var only = args.Length > 1 ? args[1] : null;
var justImage = args.Length > 2 && (args[2] is "image" or "layers");
var justLayers = args.Length > 2 && args[2] == "layers";
var work = Path.Combine(Path.GetTempPath(), "pixelsaurr-shots");
if (Directory.Exists(work))
{
    Directory.Delete(work, recursive: true);
}

Directory.CreateDirectory(work);
AppBuilder.Configure<Pixelsaurr.App.App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();
SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());

var clip = Path.Combine(work, "holiday.mp4");
var music = Path.Combine(work, "music.wav");
var photo = Path.Combine(work, "photo.png");
var svg = Path.Combine(work, "poster.svg");
var photoToEdit = args.Length > 3 ? Path.GetFullPath(args[3]) : photo;
Ffmpeg($"-f lavfi -i \"sine=frequency=330:duration=8,volume='0.2+0.8*abs(sin(3*t))':eval=frame\" -ar 48000 \"{music}\"");
var landscape = Path.Combine(work, "landscape.svg");
File.WriteAllText(landscape, """
    <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1600 1000" width="1600" height="1000">
      <defs>
        <linearGradient id="sky" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#28406f"/><stop offset="0.55" stop-color="#e58a6b"/><stop offset="1" stop-color="#ffd9a0"/></linearGradient>
        <linearGradient id="lake" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f0b083"/><stop offset="1" stop-color="#2c4a72"/></linearGradient>
      </defs>
      <rect width="1600" height="700" fill="url(#sky)"/>
      <circle cx="1080" cy="430" r="85" fill="#fff1cf"/>
      <path d="M0 560 L210 380 L380 500 L600 290 L830 520 L1010 420 L1230 560 L1430 400 L1600 520 V700 H0 Z" fill="#8a6f93"/>
      <path d="M600 290 L530 358 L585 348 L615 372 L650 345 L700 390 Z" fill="#f6e6e4"/>
      <path d="M0 640 L170 540 L360 620 L560 500 L760 640 L980 560 L1190 650 L1400 550 L1600 640 V720 H0 Z" fill="#4f5480"/>
      <rect y="690" width="1600" height="310" fill="url(#lake)"/>
      <path d="M960 720 H1200 M1000 760 H1160 M930 800 H1230 M1020 850 H1140" stroke="#ffe9c4" stroke-width="8" stroke-linecap="round" opacity="0.7"/>
      <path d="M0 1000 V780 Q260 730 480 850 T900 1000 Z" fill="#1f3140"/>
      <path d="M150 790 L205 610 L260 790 Z M250 830 L320 620 L390 830 Z M60 800 L105 670 L150 800 Z" fill="#17252f"/>
    </svg>
    """);
ImageExporter.Export(ImageImporter.Import(landscape, new SKSizeI(1600, 1000)).Layers[0].Pixels, null, photo, new ExportOptions(Pixelsaurr.Imaging.ExportFormat.Png));
if (only == "opacity")
{
    OpacityShot.Run(photo, Path.Combine(output, "opacity.png"));
    return;
}

Ffmpeg($"-loop 1 -framerate 25 -i \"{photo}\" -f lavfi -i sine=frequency=220:duration=12 -vf \"crop=1280:720:x='26*t':y='20*t',scale=640:360\" -t 12 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest \"{clip}\"");
File.WriteAllText(svg, """
    <svg xmlns="http://www.w3.org/2000/svg" width="1080" height="1080">
      <rect x="80" y="80" width="920" height="920" rx="40" fill="#2b4c7e"/>
      <circle cx="540" cy="430" r="230" fill="#f2b134"/>
      <polygon points="540,620 800,900 280,900" fill="#ed553b"/>
      <text x="540" y="200" font-family="sans-serif" font-size="90" text-anchor="middle" fill="#ffffff">Pixelsaurr</text>
    </svg>
    """);

foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
{
    foreach (var language in new[] { "en", "es" })
    {
        var variant = $"{theme.ToString().ToLowerInvariant()}-{language}";
        if (only is null || only == variant)
        {
            Capture(theme, language, Path.Combine(output, variant));
            Sheet(Path.Combine(output, variant), Path.Combine(output, "sheets", variant));
        }
    }
}

Console.WriteLine(output);
return;

void Capture(AppTheme theme, string language, string folder)
{
    Directory.CreateDirectory(folder);
    var home = Path.Combine(work, "home", $"{theme}-{language}");
    var environment = new Dictionary<string, string> { ["HOME"] = home };
    var audio = new AudioDevicePlatform(
        _ => new SilentMicrophone(),
        _ => throw new InvalidOperationException("no audio output"),
        () => ["Microphone (USB Audio)"]);
    using var services = new AppServices(new AppPaths(k => environment.GetValueOrDefault(k), isWindows: false), new SkiaRasterCodec(), audio);
    var settings = services.Settings.Clone();
    settings.Theme = theme;
    settings.Language = language;
    services.UpdateSettings(settings);
    Localizer.Instance.SetLanguage(language);
    ThemeService.Apply(theme);

    var window = new MainWindow { Width = 1366, Height = 768 };
    var dialogs = new DialogService(window);
    var main = new MainWindowViewModel(services, dialogs);
    window.DataContext = main;
    window.Show();

    var number = 0;
    void Shot(string name, TopLevel? target = null)
    {
        Settle();
        var frame = (target ?? window).CaptureRenderedFrame() ?? throw new InvalidOperationException("nothing rendered");
        frame.Save(Path.Combine(folder, $"{++number:000}-{name}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    void Dialog(string name, Window dialog)
    {
        dialog.Show();
        Shot(name, dialog);
        Dropdowns(name, dialog);
        dialog.Close();
    }

    // Opens a menu of the menu bar, then each submenu named after it.
    void Menu(string name, params string[] headers)
    {
        var bar = window.GetLogicalDescendants().OfType<Menu>().First();
        ItemsControl parent = bar;
        foreach (var key in headers)
        {
            var item = parent.Items.OfType<MenuItem>().First(i => Equals(i.Header, Localizer.Instance[key]));
            item.IsSubMenuOpen = true;
            Settle(5);
            parent = item;
        }

        Shot("menu-" + name);
        bar.Close();
        Settle(5);
    }

    // Every drop-down list and colour picker that is on screen.
    void Dropdowns(string name, TopLevel root)
    {
        Settle(5);
        var index = 0;
        foreach (var combo in root.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.FindAncestorOfType<ColorPicker>() is null).ToList())
        {
            combo.IsDropDownOpen = true;
            Shot($"{name}-list{++index}", root);
            combo.IsDropDownOpen = false;
            Settle(3);
        }

        if (root.GetVisualDescendants().OfType<ColorPicker>().FirstOrDefault(c => c.IsEffectivelyVisible) is { } picker
            && picker.GetVisualDescendants().OfType<DropDownButton>().FirstOrDefault() is { Flyout: { } flyout } button)
        {
            flyout.ShowAt(button);
            Shot($"{name}-color", root);
            flyout.Hide();
            Settle(3);
        }
    }

    void Tooltip<T>(string name, Func<T, bool> pick)
        where T : Control
    {
        var control = window.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && ToolTip.GetTip(c) is not null && pick(c));
        ToolTip.SetIsOpen(control, true);
        Shot("tooltip-" + name);
        ToolTip.SetIsOpen(control, false);
        Settle(3);
    }

    void Open(string path) => Wait(main.OpenPathAsync(path));

    // The room a maximized window has on a 1366×768 and on a 1920×1080 screen, without title bar and taskbar.
    void EditorScreens()
    {
        main.Guide.CloseCommand.Execute(null);
        Open(photo);
        Open(clip);
        var video = (VideoDocumentViewModel)main.ActiveDocument!;
        Wait(video.ImportAsync([music], addToTimeline: true));
        video.SeekTo(Pixelsaurr.Core.Timeline.MediaTime.FromSeconds(3));
        foreach (var (width, height) in new[] { (1366, 697), (1920, 1009) })
        {
            (window.Width, window.Height) = (width, height);
            main.Notice = string.Empty;
            video.SelectClip(video.Project.Tracks[0].Clips[0].Id, additive: false);
            Settle(40);
            Shot($"{width}-editor");
            var tools = window.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "ToolsScroll" && v.IsEffectivelyVisible);
            var viewer = window.GetVisualDescendants().OfType<Pixelsaurr.App.Controls.VideoViewer>().First(v => v.IsEffectivelyVisible);
            var rows = window.GetVisualDescendants().OfType<TimelineCanvas>().First(v => v.IsEffectivelyVisible);
            Console.WriteLine($"  {width}: viewer {viewer.Bounds.Width:0}×{viewer.Bounds.Height:0}, timeline {rows.Bounds.Width:0}×{rows.Bounds.Height:0}, tools {tools.Extent.Height:0} in {tools.Viewport.Height:0}");
            tools.Offset = new Vector(0, tools.Extent.Height);
            Shot($"{width}-tools-end");
            tools.Offset = default;
            video.IsMicrophoneOn = true;
            Wait(video.MicrophoneReady);
            Settle(30);
            Shot($"{width}-microphone");
            video.IsMicrophoneOn = false;
            tools.Offset = default;
            video.ShowsSilences = true;
            Wait(video.EnvelopesReady);
            Settle(30);
            Shot($"{width}-silences");
            video.ShowsSilences = false;
            tools.Offset = default;
            main.Notice = Localizer.Instance.Format("Summary_Done", "holiday - " + Localizer.Instance["Summary_Suffix"] + ".pixelsaurr", @"C:\Users\Mini\Videos\Holiday");
            Shot($"{width}-notice");
            main.Notice = string.Empty;
        }
    }

    void LayerScreens(RasterDocumentViewModel raster)
    {
        var title = new RasterLayer("Lake", new PixelBuffer(raster.Raster.Width, raster.Raster.Height));
        using (var pinned = new PinnedPixels(title.Pixels))
        using (var surface = pinned.CreateSurface())
        using (var font = new SKFont(SKTypeface.Default, 260))
        using (var paint = new SKPaint { Color = SKColors.White, IsAntialias = true })
        {
            surface.Canvas.DrawText("LAKE", 480, 420, font, paint);
            surface.Flush();
        }

        title.Effects = new LayerEffectsViewModel(null, 1000, false) { HasOutline = true, OutlineColor = Avalonia.Media.Colors.DarkSlateBlue }.Effects;
        raster.Raster.Add(title);
        raster.SelectedLayer = title;
        Shot("image-effects");
        raster.SeesBefore = true;
        Settle(40);
        Shot("image-before");
        raster.SeesBefore = false;
        var birds = new RasterLayer("Birds", PixelBuffer.Empty(raster.Raster.Width, raster.Raster.Height));
        raster.Raster.Add(birds);
        raster.Select(title, birds);
        raster.GroupCommand.Execute(null);
        raster.AddLayerCommand.Execute(null);
        raster.Select(title, birds);
        Wait(raster.DrawThumbnailsAsync());
        Shot("image-folders");
        raster.SelectedLayer = title;
        raster.SelectedTool = raster.Tools.First(t => t.Kind == RasterToolKind.Move);
        Settle(20);
        Shot("image-layer-handles");
        var canvas = (ICanvasInputHandler)raster;
        var box = raster.BoxOf(title)!.Value.Bounds;
        canvas.PointerPressed(new CanvasPointer(box.CenterX, box.CenterY, false, KeyModifiers.None, 1));
        canvas.PointerMoved(new CanvasPointer((raster.Raster.Width / 2.0) + 3, (raster.Raster.Height / 2.0) - 4, false, KeyModifiers.None, 0), true);
        Settle(20);
        Shot("image-layer-guides");
        canvas.KeyDown(new KeyEventArgs { Key = Key.Escape });
        canvas.PointerReleased(new CanvasPointer(box.CenterX, box.CenterY, false, KeyModifiers.None, 0));
        Wait(raster.TransformItemsAsync([title], Matrix2D.Scale(1.4, 1.4, box.Center) * Matrix2D.Rotation(20, box.Center), "Doc_RotateLayer", shows: false));
        Settle(20);
        Shot("image-layer-turned");
        raster.Undo();
        raster.ToggleLockedCommand.Execute(raster.Rows[^1]);
        raster.SelectedLayer = title;
        raster.SelectedTool = raster.Tools.First(t => t.Kind == RasterToolKind.Crop);
        Settle(20);
        Shot("image-layer-crop");
        raster.SelectedTool = raster.Tools.First(t => t.Kind == RasterToolKind.Straighten);
        raster.StraightenAngle = 12;
        Settle(40);
        Shot("image-layer-straighten");
        raster.StraightenAngle = 0;
        raster.ToggleLockedCommand.Execute(raster.Rows[^1]);
        raster.Raster.Arrange(raster.Raster.Tree.Without([raster.Raster.Tree[^1].Item]), raster.Raster.Width, raster.Raster.Height);
    }

    if (args.Length > 2 && args[2] == "editor")
    {
        EditorScreens();
        window.DataContext = null;
        window.Hide();
        return;
    }

    Shot("start-guide");
    main.Guide.NextCommand.Execute(null);
    main.Guide.NextCommand.Execute(null);
    Shot("start-guide-voice");
    main.Guide.CloseCommand.Execute(null);
    Shot("start-empty");
    Menu("file-nothing-open", "Menu_File");
    Menu("edit-nothing-open", "Menu_Edit");
    Menu("view-nothing-open", "Menu_View");
    Menu("help", "Menu_Help");
    Tooltip<Button>("card", _ => true);
    Open(photoToEdit);
    var raster = (RasterDocumentViewModel)main.ActiveDocument!;
    Shot("image-photo-open");
    if (justLayers)
    {
        LayerScreens(raster);
        window.DataContext = null;
        window.Hide();
        return;
    }

    raster.AddLayerCommand.Execute(null);
    raster.ToggleLockedCommand.Execute(raster.Rows[0]);
    raster.ClearSelectionCommand.Execute(null);
    raster.PaintableLayer();
    Shot("image-message");
    raster.Undo();
    raster.SelectedTool = raster.Tools.First(t => t.Kind == RasterToolKind.Brush);
    Shot("image-editor");
    Menu("file-image", "Menu_File");
    Menu("edit-image", "Menu_Edit");
    Menu("view-image", "Menu_View");
    Menu("image", "Menu_Image");
    Menu("adjustments", "Menu_Image", "Menu_Adjustments");
    Menu("layer", "Menu_Layer");
    Tooltip<Panel>("tool", _ => true);
    Tooltip<Button>("disabled", b => !b.IsEffectivelyEnabled);
    Dropdowns("image-editor", window);
    raster.ShowGoals = false;
    Shot("image-goals-folded");
    raster.ShowGoals = true;
    raster.SubjectFinder = new SubjectFinder(SubjectFinder.BundledModel, () => long.MaxValue);
    var finding = raster.StartRemoveBackgroundCommand.ExecuteAsync(null);
    Settle(60);
    Shot("image-background-finding");
    Wait(finding);
    Shot("image-background-marked");
    raster.SelectedCorrection = raster.Corrections[1];
    raster.BrushSize = Math.Round(raster.Raster.Width / 12.0);
    var pointer = (ICanvasInputHandler)raster;
    pointer.PointerPressed(new CanvasPointer(raster.Raster.Width * 0.4, raster.Raster.Height * 0.4, false, KeyModifiers.None, 1));
    pointer.PointerMoved(new CanvasPointer(raster.Raster.Width * 0.6, raster.Raster.Height * 0.5, false, KeyModifiers.None, 0), true);
    Shot("image-background-brush");
    pointer.PointerReleased(new CanvasPointer(raster.Raster.Width * 0.6, raster.Raster.Height * 0.5, false, KeyModifiers.None, 0));
    Settle(40);
    raster.SelectedCorrection = raster.Corrections[0];
    raster.SelectedBackgroundMethod = raster.BackgroundMethods[1];
    Settle(40);
    Shot("image-background-by-color");
    raster.Undo();
    Wait(raster.StartRemoveBackgroundCommand.ExecuteAsync(null));
    Wait(raster.RemoveSelectedCommand.ExecuteAsync(null));
    Shot("image-background-removed");
    raster.Undo();
    raster.Undo();
    foreach (var effect in Enum.GetValues<SubjectEffect>())
    {
        var applying = raster.ApplyToSubjectCommand.ExecuteAsync(effect);
        while (!applying.IsCompleted)
        {
            Settle(5);
            foreach (var adjustment in window.OwnedWindows.Select(w => w.DataContext).OfType<AdjustmentViewModel>().ToList())
            {
                Settle(20);
                adjustment.AcceptCommand.Execute(null);
            }
        }

        Wait(applying);
        Shot("image-subject-" + effect.ToString().ToLowerInvariant());
        raster.Undo();
    }

    Wait(raster.StartRemoveBackgroundCommand.ExecuteAsync(null));
    Wait(raster.RemoveSelectedCommand.ExecuteAsync(null));
    raster.SelectedTool = raster.Tools.First(t => t.Kind == RasterToolKind.Hide);
    Shot("image-hide");
    raster.Undo();
    raster.Undo();
    raster.SelectedTool = raster.Tools.First(t => t.Kind == RasterToolKind.Straighten);
    raster.StraightenAngle = 6;
    Shot("image-straighten");
    LayerScreens(raster);
    foreach (var tool in new[] { RasterToolKind.Wand, RasterToolKind.Spot, RasterToolKind.Clone, RasterToolKind.Fill, RasterToolKind.Crop, RasterToolKind.Shape, RasterToolKind.RectangleSelect })
    {
        raster.SelectedTool = raster.Tools.First(t => t.Kind == tool);
        Shot("image-tool-" + tool.ToString().ToLowerInvariant());
        if (tool is RasterToolKind.Crop or RasterToolKind.Shape)
        {
            Dropdowns("image-tool-" + tool.ToString().ToLowerInvariant(), window);
        }
    }

    main.AddDocument(RasterDocument.CreateBlank("New image", 1600, 900, "Background", (255, 255, 255, 255)));
    Shot("image-empty");
    if (justImage)
    {
        Dialog("adjustment-improve", new AdjustmentWindow { DataContext = new AdjustmentViewModel(AdjustmentKind.Improve) });
        Dialog("effects", new LayerEffectsWindow { DataContext = new LayerEffectsViewModel(null, 1000, coversAll: true) { HasOutline = true } });
        main.SelectedTab = main.Tabs.First(t => t == raster);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Shot("min-image");
        (window.Width, window.Height) = (1920, 1040);
        Shot("large-image");
        window.DataContext = null;
        window.Hide();
        return;
    }

    main.AddDocument(VectorDocument.CreateBlank("New illustration", Artboard.Presets[0], "Layer 1"));
    Shot("illustration-empty");
    Open(svg);
    var vector = (VectorDocumentViewModel)main.ActiveDocument!;
    Shot("illustration-empty-selection");
    vector.SelectAllCommand.Execute(null);
    Shot("illustration-selection");
    Menu("object", "Menu_Object");
    Menu("boolean", "Menu_Object", "Menu_Boolean");
    Menu("arrange", "Menu_Object", "Menu_Arrange");
    Menu("align", "Menu_Object", "Menu_Align");
    Dropdowns("illustration", window);
    foreach (var tool in new[] { VectorToolKind.DirectSelect, VectorToolKind.Pencil })
    {
        vector.SelectedTool = vector.Tools.First(t => t.Kind == tool);
        Shot("illustration-tool-" + tool.ToString().ToLowerInvariant());
    }

    vector.SelectedTool = vector.Tools[0];

    var empty = main.AddDocument(VideoDocument.CreateBlank("New video", VideoSettings.Default, "Video 1", "Audio 1"));
    Shot("video-empty");

    Open(clip);
    var video = (VideoDocumentViewModel)main.ActiveDocument!;
    Wait(video.ImportAsync([music], addToTimeline: true));
    video.AddAudioTrackCommand.Execute(null);
    video.SelectClip(video.Project.Tracks[0].Clips[0].Id, additive: false);
    video.SeekTo(Pixelsaurr.Core.Timeline.MediaTime.FromSeconds(3));
    video.TrackHeaders.First(h => h.HasAudioControls).IsArmed = true;
    Wait(video.MicrophoneReady);
    Settle(60);
    Shot("video-editor");
    Menu("file-video", "Menu_File");
    Menu("view-video", "Menu_View");
    Dropdowns("video", window);
    var library = window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "LibraryList");
    library.ContextMenu!.Open(library);
    Shot("context-library");
    library.ContextMenu.Close();
    Tooltip<ToggleButton>("track", _ => true);
    Button WithFlyout(Func<Button, bool> pick) =>
        window.GetVisualDescendants().OfType<Button>().First(b => b.Flyout is not null && b is not DropDownButton && b.IsEffectivelyVisible && pick(b));

    void OpenFlyout(Button button, string name)
    {
        button.Flyout!.ShowAt(button);
        Shot(name);
        Dropdowns(name, window);
        button.Flyout.Hide();
    }

    OpenFlyout(WithFlyout(b => b.Flyout is Flyout), "record-options");
    OpenFlyout(WithFlyout(b => b.Classes.Contains("rowmenu")), "row-menu");
    var row = video.TrackHeaders.First(h => h.HasAudioControls);
    (row.IsMuted, row.IsSolo) = (true, true);
    Shot("row-switches-on");
    (row.IsMuted, row.IsSolo) = (false, false);
    {
        var canvas = window.GetVisualDescendants().OfType<TimelineCanvas>().First();
        canvas.ContextMenu!.Open(canvas);
        Shot("context-clip");
        canvas.ContextMenu.Close();
    }

    // The sound panel, with the music row improved.
    video.ClearSelection();
    video.ShowEnhancementCommand.Execute(video.Project.Tracks.First(t => t.Kind == TrackKind.Audio && !t.Clips.IsEmpty));
    Shot("video-sound-panel");
    video.ImproveVoiceCommand.Execute(null);
    Wait(video.ProfilesReady);
    Settle(30);
    Wait(video.ImprovedWaveformsReady);
    Settle(30);
    Shot("video-sound-improved");
    Dropdowns("sound", window);
    video.HearOriginal = true;
    Settle(30);
    Shot("video-sound-compare");
    video.HearOriginal = false;

    // The improved row too loud, then silenced.
    var loudRow = video.Project.Tracks.First(t => t.Kind == TrackKind.Audio && !t.Clips.IsEmpty);
    video.SetTrackVolume(loudRow, 200);
    video.TargetDecibels = -12;
    video.SelectClip(loudRow.Clips[^1].Id, additive: false);
    video.ClipVolumePercent = 200;
    video.ClearSelection();
    video.ShowEnhancementCommand.Execute(loudRow);
    Wait(video.ImprovedWaveformsReady);
    Settle(30);
    Shot("video-sound-too-loud");
    video.SetTrackMuted(loudRow, true);
    Settle(30);
    Shot("video-sound-muted");
    video.SetTrackMuted(loudRow, false);
    video.SetTrackVolume(loudRow, 100);
    video.RemoveImprovementsCommand.Execute(null);
    video.ClearSelection();

    // A take in the middle of being recorded.
    var wait = video.CountdownIndex;
    video.CountdownIndex = 0;
    video.SeekTo(Pixelsaurr.Core.Timeline.MediaTime.Zero);
    Wait(video.ToggleRecordingCommand.ExecuteAsync(null));
    var recorded = System.Diagnostics.Stopwatch.StartNew();
    while (recorded.Elapsed < TimeSpan.FromSeconds(4))
    {
        Settle(3);
        video.Tick();
    }

    Shot("video-recording");
    video.StopRecording();
    video.CountdownIndex = wait;
    video.Document.History.Undo();

    // Transitions, driven with the mouse as a user would.
    video.ClearSelection();
    video.SeekTo(Pixelsaurr.Core.Timeline.MediaTime.FromSeconds(4));
    video.SplitAtPlayheadCommand.Execute(null);
    video.SeekTo(Pixelsaurr.Core.Timeline.MediaTime.FromSeconds(8));
    video.SplitAtPlayheadCommand.Execute(null);
    Settle(20);
    Shot("video-cuts");

    // Zoom with the buttons, then the scroll bar with the mouse.
    video.SeekTo(Pixelsaurr.Core.Timeline.MediaTime.FromSeconds(6));
    video.ZoomInCommand.Execute(null);
    Shot("video-zoom-1");
    video.ZoomInCommand.Execute(null);
    Shot("video-zoom-2");
    var bar = window.GetVisualDescendants().OfType<TimelineScrollBar>().First(b => b.IsEffectivelyVisible);
    Point OnBar(double fraction) => bar.TranslatePoint(new Point(bar.Bounds.Width * fraction, bar.Bounds.Height / 2), window)!.Value;
    window.MouseDown(OnBar(0.8), MouseButton.Left);
    window.MouseUp(OnBar(0.8), MouseButton.Left);
    Console.WriteLine($"  click bar: from {video.Viewport.Origin.TotalSeconds:0.00}");
    var handle = bar.TranslatePoint(bar.HandleBounds.Center, window)!.Value;
    window.MouseDown(handle, MouseButton.Left);
    window.MouseMove(handle - new Point(200, 0), RawInputModifiers.LeftMouseButton);
    window.MouseUp(handle - new Point(200, 0), MouseButton.Left);
    Console.WriteLine($"  drag bar: from {video.Viewport.Origin.TotalSeconds:0.00}");
    Shot("video-scrolled");
    for (var i = 0; i < 6; i++)
    {
        video.ZoomInCommand.Execute(null);
    }

    Shot("video-zoom-frames");
    video.FitTimelineCommand.Execute(null);
    Shot("video-zoom-fit");
    var timeline = window.GetVisualDescendants().OfType<TimelineCanvas>().First();
    Point OnTimeline(double seconds, double fromRowBottom)
    {
        var row = timeline.Rows().First(r => r.Track.Kind == TrackKind.Video);
        var local = new Point(TimelineCanvas.HeaderWidth + video.Viewport.ToX(Pixelsaurr.Core.Timeline.MediaTime.FromSeconds(seconds)), row.Top + row.Height - fromRowBottom);
        return timeline.TranslatePoint(local, window)!.Value;
    }

    void Drag(Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left);
        Settle(2);
        window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        Settle(2);
        window.MouseUp(to, MouseButton.Left);
        Settle(10);
    }

    void Report(string step) => Console.WriteLine($"  {step}: " + string.Join(", ",
        Transitions.On(video.Project.Tracks[0], video.Rate).Select(t => $"{t.Kind} {t.Start.TotalSeconds:0.00}-{t.End.TotalSeconds:0.00}")));

    Drag(OnTimeline(4, 11), OnTimeline(4, 11));
    Report("click +");
    var chips = window.GetVisualDescendants().OfType<Button>().Where(b => b.Tag is TransitionKind).ToList();
    var black = chips.First(b => b.Tag is TransitionKind.FadeBlack);
    Drag(black.TranslatePoint(new Point(black.Bounds.Width / 2, black.Bounds.Height / 2), window)!.Value, OnTimeline(8, 20));
    Report("drag chip");
    var white = chips.First(b => b.Tag is TransitionKind.FadeWhite);
    var whiteCentre = white.TranslatePoint(new Point(white.Bounds.Width / 2, white.Bounds.Height / 2), window)!.Value;
    video.SeekTo(Pixelsaurr.Core.Timeline.MediaTime.Zero);
    video.ClearSelection();
    Drag(whiteCentre, whiteCentre);
    Report("click chip");
    Drag(OnTimeline(4.25, 11), OnTimeline(5, 11));
    Report("drag edge");
    video.SeekTo(Pixelsaurr.Core.Timeline.MediaTime.FromSeconds(4));
    Settle(60);
    Shot("video-transition-selected");
    Dropdowns("transition", window);
    Tooltip<Button>("transition", b => b.Tag is TransitionKind.CrossDissolve);
    video.RemoveTransitionCommand.Execute(null);
    Drag(whiteCentre, OnTimeline(13, 11));
    Settle(10);
    Shot("video-transition-refused");

    var export = new ExportVideoViewModel(video.Project.Settings, video.Project.Duration, isAudible: true);
    Dialog("export-video", new ExportVideoWindow { DataContext = export });
    export.ShowsAdvanced = true;
    export.Size = export.Sizes[^1];
    export.Quality = export.Qualities[^1];
    Dialog("export-video-advanced", new ExportVideoWindow { DataContext = export });
    var exporting = video.ExportToAsync(
        new ExportSettings(Pixelsaurr.Media.Export.ExportFormat.WebM, 1920, 1080, video.Rate, UseHardware: false), FFmpegExecutable.Detect()!, Path.Combine(work, "holiday-final.webm"));
    while (video.ExportPercent < 30)
    {
        Settle(1);
    }

    Shot("video-exporting");
    Wait(exporting);
    Shot("video-exported");

    // The smallest size the window allows.
    (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
    Shot("min-video");
    video.TimelineScroll = TimelineCanvas.VideoTrackHeight;
    Shot("min-video-rows");
    video.TimelineScroll = 0;
    video.CloseExportMessageCommand.Execute(null);
    var countdown = video.CountdownIndex;
    video.CountdownIndex = 0;
    Wait(video.ToggleRecordingCommand.ExecuteAsync(null));
    Settle(40);
    Shot("min-video-recording");
    video.StopRecording();
    video.CountdownIndex = countdown;
    main.SelectedTab = main.Tabs.First(t => t == vector);
    Shot("min-illustration");
    main.SelectedTab = main.Tabs.First(t => t == raster);
    Shot("min-image");
    (window.Width, window.Height) = (1366, 768);

    var recent = services.Settings.Clone();
    recent.AddRecentFile(Path.Combine(work, "missing-project.pixelsaurr"));
    recent.AddRecentFile(svg);
    recent.AddRecentFile(clip);
    services.UpdateSettings(recent);
    main.SelectedTab = main.StartPage;
    Shot("start-recent");
    Menu("recent", "Menu_File", "Cmd_OpenRecent");
    main.BusyText = Localizer.Instance.Format("Busy_Opening", "holiday.mp4");
    main.IsBusy = true;
    Shot("busy");
    main.IsBusy = false;

    Dialog("settings", new SettingsWindow { DataContext = new SettingsViewModel(services) });
    Dialog("new-image", new NewDocumentWindow { DataContext = new NewDocumentViewModel(DocumentKind.Raster) });
    Dialog("new-illustration", new NewDocumentWindow { DataContext = new NewDocumentViewModel(DocumentKind.Vector) });
    Dialog("new-video", new NewDocumentWindow { DataContext = new NewDocumentViewModel(DocumentKind.Video) });
    Dialog("shortcuts", new ShortcutsWindow { DataContext = new ShortcutsViewModel() });
    Dialog("resize", new ResizeWindow { DataContext = new ResizeViewModel(Localizer.Instance["Cmd_ResizeImage"].TrimEnd('…'), 1600, 1000, showMethod: true) });
    Dialog("canvas-size", new CanvasSizeWindow { DataContext = new CanvasSizeViewModel(1600, 1000) });
    Dialog("export-image", new ExportImageWindow { DataContext = new ExportImageViewModel(hasMetadata: true, hasTransparency: true) });
    Dialog("adjustment", new AdjustmentWindow { DataContext = new AdjustmentViewModel(AdjustmentKind.Levels) });
    Dialog("adjustment-improve", new AdjustmentWindow { DataContext = new AdjustmentViewModel(AdjustmentKind.Improve) });
    Dialog("effects", new LayerEffectsWindow { DataContext = new LayerEffectsViewModel(null, 1000, coversAll: true) { HasOutline = true } });
    Dialog("text-tool", new TextToolWindow { DataContext = new TextToolViewModel(["Inter", "Arial"], "Inter", 48, Avalonia.Media.Colors.White) });
    Dialog("vector-export", new VectorExportWindow
    {
        DataContext = new VectorExportViewModel(true, new Artboard("Custom", 1080, 1080), null),
    });
    Dialog("relink", new RelinkWindow
    {
        DataContext = new RelinkViewModel([new MediaReference(MediaKind.Video, Path.Combine(work, "moved.mp4"))], dialogs),
    });
    Dialog("recovery", new RecoveryWindow
    {
        DataContext = new RecoveryViewModel([new RecoverableDocument(new AutosaveInfo(Guid.NewGuid(), DocumentKind.Raster, "poster", null, new DateTimeOffset(2026, 12, 20, 18, 30, 0, TimeSpan.Zero)), "poster.pixelsaurr", "session")]),
    });

    var error = dialogs.ShowMessageAsync(Localizer.Instance["Error_OpenTitle"], Localizer.Instance.Format("Error_UnknownFormat", "notes.xyz"));
    Settle();
    var errorBox = window.OwnedWindows[^1];
    Shot("error-message", errorBox);
    errorBox.Close();
    Wait(error);

    var message = dialogs.AskSaveChangesAsync("holiday");
    Settle();
    var box = window.OwnedWindows[^1];
    Shot("save-changes", box);
    box.Close();
    Wait(message);

    Console.WriteLine($"{theme} {language}: {number} screens");
    foreach (var document in main.Tabs.OfType<DocumentViewModel>())
    {
        document.Close();
    }

    window.DataContext = null;
    window.Hide();
}

static void Settle(int rounds = 25)
{
    for (var i = 0; i < rounds; i++)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(20);
    }
}

static void Wait(Task task)
{
    var deadline = Environment.TickCount64 + 60_000;
    while (!task.IsCompleted)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(5);
        if (Environment.TickCount64 > deadline)
        {
            throw new TimeoutException("a screen did not get ready");
        }
    }

    task.GetAwaiter().GetResult();
}

static void Sheet(string folder, string prefix)
{
    const int Columns = 3;
    const int Rows = 3;
    const int CellWidth = 640;
    const int CellHeight = 384;
    Directory.CreateDirectory(Path.GetDirectoryName(prefix)!);
    var files = Directory.GetFiles(folder, "*.png").Order(StringComparer.Ordinal).ToList();
    for (var page = 0; page * Columns * Rows < files.Count; page++)
    {
        using var bitmap = new SKBitmap(Columns * CellWidth, Rows * CellHeight);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(128, 0, 128));
            var shown = files.Skip(page * Columns * Rows).Take(Columns * Rows).ToList();
            for (var i = 0; i < shown.Count; i++)
            {
                using var shot = SKBitmap.Decode(shown[i]);
                var scale = Math.Min(1f, Math.Min((CellWidth - 8f) / shot.Width, (CellHeight - 8f) / shot.Height));
                using var image = SKImage.FromBitmap(shot);
                var target = SKRect.Create((i % Columns * CellWidth) + 4, (i / Columns * CellHeight) + 4, shot.Width * scale, shot.Height * scale);
                canvas.DrawImage(image, target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = File.Create($"{prefix}-{page + 1}.png");
        data.SaveTo(stream);
    }
}

static void Ffmpeg(string arguments)
{
    var path = FFmpegExecutable.Detect() ?? throw new InvalidOperationException("ffmpeg not in PATH");
    using var process = Process.Start(new ProcessStartInfo(path, "-hide_banner -loglevel error -y " + arguments) { UseShellExecute = false })!;
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException("ffmpeg failed: " + arguments);
    }
}

/// <summary>A microphone that hears something like speech, at the pace of a real one, so the meter and the take show it.</summary>
internal sealed class SilentMicrophone : IAudioInput
{
    private const int Rate = 48000;

    private readonly System.Diagnostics.Stopwatch _clock = new();
    private long _read;

    public bool IsConnected => true;

    public int AvailableFrames => (int)Math.Max(0, (long)(_clock.Elapsed.TotalSeconds * Rate) - _read);

    public void StartCapture() => _clock.Start();

    public int Read(Span<short> destination)
    {
        var frames = Math.Min(AvailableFrames, destination.Length);
        for (var i = 0; i < frames; i++)
        {
            var seconds = (double)_read++ / Rate;
            var syllable = Math.Abs(Math.Sin(seconds * 9)) * (Math.Sin(seconds * 2.3) > -0.5 ? 1 : 0.05);
            destination[i] = (short)(9000 * syllable * Math.Sin(seconds * 2 * Math.PI * 210));
        }

        return frames;
    }

    public void StopCapture() => _clock.Stop();

    public void Dispose()
    {
    }
}
