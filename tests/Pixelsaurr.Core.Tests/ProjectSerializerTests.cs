using Pixelsaurr.Core.Vector;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Core.Tests;

public sealed class ProjectSerializerTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ProjectSerializer _serializer = new(new RawCodec(), "test");

    public void Dispose() => _temp.Dispose();

    private async Task<T> RoundTrip<T>(T document, string name = "doc.pixelsaurr")
        where T : Document
    {
        var path = _temp.File(name);
        await _serializer.SaveAsync(ProjectSerializer.CreateSnapshot(document), path, TestContext.Current.CancellationToken);
        return Assert.IsType<T>(_serializer.Load(path, _temp.File("embedded")));
    }

    [Fact]
    public async Task Raster_round_trip_keeps_layers_and_pixels()
    {
        var document = RasterDocument.CreateBlank("Photo", 4, 3, "Background", (10, 20, 30, 255));
        var top = new RasterLayer("Top", new PixelBuffer(4, 3))
        {
            IsVisible = false,
            IsLocked = true,
            Opacity = 0.5,
            BlendMode = BlendMode.Multiply,
        };
        top.Pixels.Pixels[5] = 77;
        document.Add(top);

        var loaded = await RoundTrip(document);

        Assert.Equal(document.Id, loaded.Id);
        Assert.Equal("Photo", loaded.Title);
        Assert.Equal((4, 3), (loaded.Width, loaded.Height));
        Assert.Equal(2, loaded.Layers.Count);
        Assert.Equal(document.Layers[0].Pixels.Pixels, loaded.Layers[0].Pixels.Pixels);
        var loadedTop = loaded.Layers[1];
        Assert.Equal(("Top", false, true, 0.5, BlendMode.Multiply), (loadedTop.Name, loadedTop.IsVisible, loadedTop.IsLocked, loadedTop.Opacity, loadedTop.BlendMode));
        Assert.Equal(77, loadedTop.Pixels.Pixels[5]);
        Assert.False(loaded.IsDirty);
        Assert.Equal(_temp.File("doc.pixelsaurr"), loaded.FilePath);
    }

    [Fact]
    public async Task Folders_are_saved_with_everything_they_have()
    {
        var document = RasterDocument.CreateBlank("Photo", 4, 3, "Background", (10, 20, 30, 255));
        var (inner, outer) = (new RasterFolder("Inner"), new RasterFolder("Outer")
        {
            IsVisible = false,
            IsLocked = true,
            Opacity = 0.25,
            BlendMode = BlendMode.Screen,
            IsCollapsed = true,
            Mask = new LayerMask(4, 3, [.. Enumerable.Range(0, 12).Select(i => (byte)(i * 20))]),
            IsMaskOn = false,
        });
        var (one, two) = (new RasterLayer("One", new PixelBuffer(4, 3)), new RasterLayer("Two", new PixelBuffer(4, 3)));
        document.Arrange([document.Tree[0], new LayerNode(outer, [new LayerNode(one), new LayerNode(inner, [new LayerNode(two)])])], 4, 3);

        var loaded = await RoundTrip(document);

        Assert.Equal(document.Tree.All().Select(n => (n.Item.Id, n.Item.Name, n.Children.Count)), loaded.Tree.All().Select(n => (n.Item.Id, n.Item.Name, n.Children.Count)));
        var folder = Assert.IsType<RasterFolder>(loaded.Tree[1].Item);
        Assert.Equal((false, true, 0.25, BlendMode.Screen, true, false), (folder.IsVisible, folder.IsLocked, folder.Opacity, folder.BlendMode, folder.IsCollapsed, folder.IsMaskOn));
        Assert.Equal(outer.Mask!.Coverage, folder.Mask!.Coverage);
    }

    [Fact]
    public async Task A_project_without_folders_is_written_like_before_them()
    {
        var document = RasterDocument.CreateBlank("Photo", 4, 3, "Background", null);
        await RoundTrip(document, "flat.pixelsaurr");

        using var zip = ZipFile.OpenRead(_temp.File("flat.pixelsaurr"));
        using var manifest = new StreamReader(zip.GetEntry("manifest.json")!.Open());
        Assert.DoesNotContain("arrangement", await manifest.ReadToEndAsync(TestContext.Current.CancellationToken), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task What_a_layer_hides_is_saved_with_what_it_has_outside()
    {
        var document = RasterDocument.CreateBlank("Photo", 4, 3, "Background", (10, 20, 30, 255));
        var layer = document.Layers[0];
        layer.Mask = new LayerMask(4, 3, [.. Enumerable.Range(0, 12).Select(i => (byte)(i * 20))]);
        layer.IsMaskOn = false;
        layer.Effects = new LayerEffects(new ShadowEffect(new RgbaColor(1, 2, 3, 4), 0.5, -6, 7, 8), new OutlineEffect(RgbaColor.White, 9));
        layer.Outside = [new LayerPiece(new PixelBuffer(2, 1), -2, 0, new LayerMask(2, 1, [7, 200])), new LayerPiece(new PixelBuffer(1, 1), 4, 0)];

        var loaded = ((RasterDocument)await RoundTrip(document)).Layers[0];

        Assert.Equal(layer.Mask.Coverage, loaded.Mask!.Coverage);
        Assert.False(loaded.IsMaskOn);
        Assert.Equal(layer.Effects, loaded.Effects);
        Assert.Equal([7, 200], loaded.Outside[0].Mask!.Coverage);
        Assert.Null(loaded.Outside[1].Mask);
    }

    [Fact]
    public async Task Vector_round_trip_keeps_the_whole_editable_scene()
    {
        var document = VectorDocument.CreateBlank("Logo", Artboard.Presets[0], "Layer 1");
        var group = new VectorGroup("Group") { Opacity = 0.8, Transform = Matrix2D.Rotation(30) };
        var gradient = new ShapeStyle(
            LinearGradientPaint.Between(new RgbaColor(255, 0, 0, 128), RgbaColor.White, 45),
            new StrokeStyle(new SolidPaint(RgbaColor.Black), 2.5, [4, 2], StrokeCap.Round, StrokeJoin.Bevel));
        group.Children.Add(new VectorShape("Rect", new RectangleGeometry(100, 50, 8), gradient)
        {
            IsLocked = true,
            Transform = Matrix2D.Translation(10, 20) * Matrix2D.Scale(2, 1),
        });
        group.Children.Add(new VectorShape("Star", new PolygonGeometry(5, 40, IsStar: true, InnerRatio: 0.4),
            new ShapeStyle(RadialGradientPaint.Between(RgbaColor.White, RgbaColor.Black), null)));
        var path = new PathGeometry([new PathFigure([
            PathNode.Corner(0, 0),
            new PathNode(new Point2(50, 0), new Point2(40, -10), new Point2(60, 10), NodeKind.Smooth),
            PathNode.Corner(50, 50)], IsClosed: true)], FillRule.EvenOdd);
        document.LayerAt(0).Children.Add(group);
        document.LayerAt(0).Children.Add(new VectorShape("Path", path));
        document.LayerAt(0).Children.Add(new VectorShape("Text", new TextGeometry("Hello\nworld", "DejaVu Sans", 24, Bold: true)));
        document.Images["img1"] = [1, 2, 3, 4];
        document.LayerAt(0).Children.Add(new VectorShape("Photo", new ImageGeometry("img1", 30, 20)));
        document.Images["unused"] = [9];

        var loaded = await RoundTrip(document);

        Assert.Equal(Artboard.Presets[0], loaded.Artboard);
        var layer = Assert.IsType<VectorGroup>(Assert.Single(loaded.Layers));
        var loadedGroup = Assert.IsType<VectorGroup>(layer.Children[0]);
        Assert.Equal(0.8, loadedGroup.Opacity);
        Assert.True(loadedGroup.Transform.NearlyEquals(Matrix2D.Rotation(30)));
        var rect = Assert.IsType<VectorShape>(loadedGroup.Children[0]);
        Assert.Equal(("Rect", true), (rect.Name, rect.IsLocked));
        Assert.Equal(new RectangleGeometry(100, 50, 8), rect.Geometry);
        Assert.Equal(gradient, rect.Style);
        Assert.Equal(Matrix2D.Translation(10, 20) * Matrix2D.Scale(2, 1), rect.Transform);
        Assert.Same(loadedGroup, rect.Parent);
        Assert.Equal(new PolygonGeometry(5, 40, true, 0.4), ((VectorShape)loadedGroup.Children[1]).Geometry);
        Assert.IsType<RadialGradientPaint>(((VectorShape)loadedGroup.Children[1]).Style.Fill);
        Assert.Equal(path, ((VectorShape)layer.Children[1]).Geometry);
        Assert.Equal(new TextGeometry("Hello\nworld", "DejaVu Sans", 24, Bold: true), ((VectorShape)layer.Children[2]).Geometry);
        Assert.Equal([1, 2, 3, 4], loaded.Images["img1"]);
        Assert.False(loaded.Images.ContainsKey("unused"));
    }

    [Fact]
    public async Task Video_round_trip_references_external_media_and_embeds_recordings()
    {
        var external = _temp.File("clip.mp4");
        await File.WriteAllTextAsync(external, "video", TestContext.Current.CancellationToken);
        var recording = _temp.File("voz.wav");
        await File.WriteAllTextAsync(recording, "RIFF-voice", TestContext.Current.CancellationToken);

        var document = VideoDocument.CreateBlank("Video", new VideoSettings(1280, 720, FrameRate.Fps2997), "V1", "A1");
        var properties = new MediaProperties(
            MediaTime.FromRational(300, 1, 30),
            "mov,mp4",
            new VideoStreamProperties("h264", 1920, 1080, FrameRate.Fps2997),
            new AudioStreamProperties("aac", 48000, 2));
        var clipMedia = new MediaReference(MediaKind.Video, external, properties: properties);
        var voiceMedia = new MediaReference(MediaKind.Audio, recording, isEmbedded: true);
        document.Media.Add(clipMedia);
        document.Media.Add(voiceMedia);
        var frame = FrameRate.Fps2997.FrameDuration;
        var videoId = Guid.NewGuid();
        var audioId = Guid.NewGuid();
        var videoClip = new Clip(videoId, clipMedia.Id, frame * 30, frame * 60, frame * 90) { LinkedClipId = audioId };
        var audioClip = new Clip(audioId, clipMedia.Id, frame * 30, frame * 60, frame * 90)
        {
            LinkedClipId = videoId,
            Volume = 0.7,
            FadeIn = MediaTime.FromSeconds(0.25),
            FadeOut = MediaTime.FromSeconds(0.5),
        };
        videoClip = videoClip with
        {
            TransitionIn = new Transition(TransitionKind.FadeWhite, MediaTime.FromSeconds(0.5)),
            TransitionOut = new Transition(TransitionKind.FadeBlack, MediaTime.FromSeconds(1)),
        };
        document.Tracks[0].Clips = [videoClip];
        document.Tracks[1].Clips = [audioClip];
        document.Tracks[1].IsMuted = true;
        document.Tracks[1].Volume = 0.5;
        document.Tracks[1].Enhancement = AudioEnhancement.Voice with { Bass = 3, NoiseAmount = 0.8 };

        var loaded = await RoundTrip(document);

        Assert.Equal(new VideoSettings(1280, 720, FrameRate.Fps2997), loaded.Settings);
        Assert.Equal(external, loaded.Media[0].Path);
        Assert.Equal(properties, loaded.Media[0].Properties);
        Assert.False(loaded.Media[0].IsEmbedded);
        Assert.True(loaded.Media[1].IsEmbedded);
        Assert.StartsWith(_temp.File("embedded"), loaded.Media[1].Path, StringComparison.Ordinal);
        Assert.Equal("RIFF-voice", await File.ReadAllTextAsync(loaded.Media[1].Path, TestContext.Current.CancellationToken));
        Assert.Equal(videoClip, Assert.Single(loaded.Tracks[0].Clips));
        Assert.Equal(audioClip, Assert.Single(loaded.Tracks[1].Clips));
        Assert.True(loaded.Tracks[1].IsMuted);
        Assert.Equal(0.5, loaded.Tracks[1].Volume);
        Assert.Equal(document.Tracks[1].Enhancement, loaded.Tracks[1].Enhancement);
        Assert.Equal(AudioEnhancement.Off, loaded.Tracks[0].Enhancement);
    }

    [Fact]
    public async Task Video_titles_round_trip_without_a_file()
    {
        var document = new VideoDocument("Titles", new VideoSettings(1280, 720, FrameRate.Fps30));
        var media = new MediaReference(MediaKind.Title, string.Empty);
        document.Media.Add(media);
        var title = new TitleSettings
        {
            Text = "Hello\nMini",
            FontFamily = "Arial",
            FontSize = 80,
            Color = new RgbaColor(10, 20, 30),
            Shadow = true,
            ShadowColor = new RgbaColor(1, 2, 3, 180),
            Border = true,
            BorderColor = new RgbaColor(4, 5, 6),
            BorderWidth = 4,
            X = 0.25,
            Y = 0.75,
        };
        var track = new Track(TrackKind.Video, "Titles") { Clips = [new Clip(Guid.NewGuid(), media.Id, MediaTime.FromSeconds(1), MediaTime.Zero, MediaTime.FromSeconds(5)) { Title = title, FadeIn = MediaTime.FromSeconds(0.5), FadeOut = MediaTime.FromSeconds(1) }] };
        document.Tracks.Add(track);

        var loaded = await RoundTrip(document);

        Assert.Empty(loaded.MissingMedia);
        var loadedMedia = Assert.Single(loaded.Media);
        Assert.Equal(MediaKind.Title, loadedMedia.Kind);
        Assert.Equal(string.Empty, loadedMedia.Path);
        Assert.True(loadedMedia.Exists);
        Assert.Null(loadedMedia.SourceLength);
        var loadedClip = Assert.Single(loaded.Tracks[0].Clips);
        Assert.Equal(title, loadedClip.Title);
        Assert.Equal(MediaTime.FromSeconds(0.5), loadedClip.FadeIn);
        Assert.Equal(MediaTime.FromSeconds(1), loadedClip.FadeOut);
    }

    [Fact]
    public async Task Speed_color_stills_markers_ducking_and_subtitles_round_trip_and_ask_for_the_newest_format()
    {
        var document = new VideoDocument("Newer", new VideoSettings(1280, 720, FrameRate.Fps30));
        var media = new MediaReference(MediaKind.Title, string.Empty);
        document.Media.Add(media);
        var clip = new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.FromSeconds(1), MediaTime.FromSeconds(5))
        {
            Title = new TitleSettings { Text = "Hi" },
            Speed = 1.5,
            Color = new ClipColor { Brightness = 10, Warmth = -20 },
            Frozen = true,
        };
        document.Tracks.Add(new Track(TrackKind.Video, "Subtitles") { IsSubtitles = true, Clips = [clip] });
        document.Tracks.Add(new Track(TrackKind.Audio, "Music") { Ducks = true, DuckDecibels = 18 });
        document.Markers = [new Marker(MediaTime.FromSeconds(2), "here")];

        Assert.Contains("\"formatVersion\": 5", await ManifestOf(document), StringComparison.Ordinal);
        var loaded = await RoundTrip(document);

        Assert.Equal(clip, Assert.Single(loaded.Tracks[0].Clips));
        Assert.True(loaded.Tracks[0].IsSubtitles);
        Assert.True(loaded.Tracks[1].Ducks);
        Assert.Equal(18, loaded.Tracks[1].DuckDecibels);
        Assert.Equal(document.Markers[0], Assert.Single(loaded.Markers));
    }

    [Fact]
    public async Task Only_a_project_with_titles_asks_for_the_newer_format()
    {
        var document = new VideoDocument("Titles", new VideoSettings(1280, 720, FrameRate.Fps30));
        var media = new MediaReference(MediaKind.Title, string.Empty);
        document.Media.Add(media);
        var track = new Track(TrackKind.Video, "Titles") { Clips = [new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.Zero, MediaTime.FromSeconds(5)) { Title = new TitleSettings { Text = "Hi" } }] };
        document.Tracks.Add(track);

        Assert.Contains("\"formatVersion\": 4", await ManifestOf(document), StringComparison.Ordinal);

        // With its last clip deleted, the title leaves no trace that would keep an earlier version from opening the file.
        track.Clips = [];
        var without = await ManifestOf(document);
        Assert.Contains("\"formatVersion\": 3", without, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Title\"", without, StringComparison.Ordinal);
    }

    private async Task<string> ManifestOf(VideoDocument document)
    {
        var path = _temp.File("manifest.pixelsaurr");
        await _serializer.SaveAsync(ProjectSerializer.CreateSnapshot(document), path, TestContext.Current.CancellationToken);
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry(ProjectFormat.ManifestEntry)!.Open());
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_video_project_saved_before_titles_opens_as_it_was()
    {
        var bytes = Zip(("manifest.json", """
            {"format":"pixelsaurr","formatVersion":3,"appVersion":"0.1.0","savedAt":"2026-12-23T10:00:00+00:00","kind":"Video",
             "documentId":"11111111-1111-1111-1111-111111111111","title":"Old",
             "video":{"settings":{"width":1280,"height":720,"frameRate":{"numerator":30,"denominator":1},"sampleRate":48000},
               "media":[{"id":"22222222-2222-2222-2222-222222222222","kind":"Image","path":"/photo.png"}],
               "tracks":[{"id":"33333333-3333-3333-3333-333333333333","kind":"Video","name":"Video 1","isMuted":false,"isSolo":false,"volume":1,
                 "clips":[{"id":"44444444-4444-4444-4444-444444444444","mediaId":"22222222-2222-2222-2222-222222222222",
                   "startTicks":0,"sourceInTicks":0,"durationTicks":10000000,"volume":1,"fadeInTicks":0,"fadeOutTicks":0}]}]}}
            """));

        var loaded = Assert.IsType<VideoDocument>(_serializer.Load(new MemoryStream(bytes), null, _temp.Path));

        var clip = Assert.Single(Assert.Single(loaded.Tracks).Clips);
        Assert.Null(clip.Title);
        Assert.Equal(MediaKind.Image, Assert.Single(loaded.Media).Kind);
    }

    [Fact]
    public async Task Video_format_2_files_still_open_and_old_clips_are_dropped()
    {
        var path = _temp.File("old.lienzo");
        await using (var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("manifest.json");
            await using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync("""
                {"format":"lienzo","formatVersion":2,"appVersion":"0","savedAt":"2026-12-19T00:00:00Z","kind":"Video",
                 "id":"11111111-1111-1111-1111-111111111111","title":"Old",
                 "video":{"settings":{"width":1280,"height":720,"framesPerSecond":29.97,"sampleRate":48000},"media":[],
                  "tracks":[{"id":"22222222-2222-2222-2222-222222222222","kind":"Video","name":"V1","muted":false,"solo":false,"volume":1,
                   "clips":[{"id":"33333333-3333-3333-3333-333333333333","mediaId":"44444444-4444-4444-4444-444444444444",
                    "timelineStart":"00:00:01","sourceIn":"00:00:00","duration":"00:00:03","volume":1,"fadeIn":"00:00:00","fadeOut":"00:00:00"}]}]}}
                """);
        }

        var loaded = Assert.IsType<VideoDocument>(_serializer.Load(path, _temp.File("embedded")));

        Assert.Equal(FrameRate.Fps2997, loaded.Settings.FrameRate);
        Assert.Empty(Assert.Single(loaded.Tracks).Clips);
    }

    [Fact]
    public async Task Moved_project_finds_media_by_relative_path()
    {
        var originalFolder = Directory.CreateDirectory(_temp.File("original")).FullName;
        var media = Path.Combine(originalFolder, "clip.mp4");
        await File.WriteAllTextAsync(media, "video", TestContext.Current.CancellationToken);
        var document = new VideoDocument("V", VideoSettings.Default);
        document.Media.Add(new MediaReference(MediaKind.Video, media));
        await _serializer.SaveAsync(ProjectSerializer.CreateSnapshot(document), Path.Combine(originalFolder, "p.pixelsaurr"), TestContext.Current.CancellationToken);

        var movedFolder = _temp.File("moved");
        Directory.Move(originalFolder, movedFolder);
        var loaded = Assert.IsType<VideoDocument>(_serializer.Load(Path.Combine(movedFolder, "p.pixelsaurr"), _temp.File("embedded")));

        Assert.Equal(Path.Combine(movedFolder, "clip.mp4"), loaded.Media[0].Path);
        Assert.Empty(loaded.MissingMedia);
    }

    [Theory]
    [InlineData("media/clip.mp4")]
    [InlineData(@"media\clip.mp4")]
    public async Task A_project_from_the_other_system_finds_its_media_by_relative_path(string relativePath)
    {
        Directory.CreateDirectory(_temp.File("media"));
        await File.WriteAllTextAsync(_temp.File("media/clip.mp4"), "video", TestContext.Current.CancellationToken);
        var document = new VideoDocument("V", VideoSettings.Default);
        document.Media.Add(new MediaReference(MediaKind.Video, _temp.File("media/clip.mp4")));
        var path = _temp.File("p.pixelsaurr");
        await _serializer.SaveAsync(ProjectSerializer.CreateSnapshot(document), path, TestContext.Current.CancellationToken);
        Assert.Contains("\"media/clip.mp4\"", ReadManifest(path), StringComparison.Ordinal);

        var foreign = JsonNode.Parse(ReadManifest(path))!;
        foreign["video"]!["media"]![0]!["path"] = "/somewhere/else/clip.mp4";
        foreign["video"]!["media"]![0]!["relativePath"] = relativePath;
        using var bytes = new MemoryStream(Zip(("manifest.json", foreign.ToJsonString())));
        var loaded = Assert.IsType<VideoDocument>(_serializer.Load(bytes, _temp.Path, _temp.File("embedded")));

        Assert.Empty(loaded.MissingMedia);
    }

    [Fact]
    public void The_name_of_a_file_is_found_in_a_path_of_the_other_system()
    {
        var foreign = OperatingSystem.IsWindows() ? "/home/someone/Videos/clip.mp4" : @"C:\Users\someone\Videos\clip.mp4";

        Assert.Equal("clip.mp4", new MediaReference(MediaKind.Video, foreign).Name);
    }

    private static string ReadManifest(string project)
    {
        using var zip = ZipFile.OpenRead(project);
        using var reader = new StreamReader(zip.GetEntry(ProjectFormat.ManifestEntry)!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task Missing_media_is_reported_not_fatal()
    {
        var document = new VideoDocument("V", VideoSettings.Default);
        document.Media.Add(new MediaReference(MediaKind.Video, "/nonexistent/clip.mp4"));

        var loaded = await RoundTrip(document);

        Assert.Equal("/nonexistent/clip.mp4", Assert.Single(loaded.MissingMedia).Path);
    }

    [Fact]
    public async Task Manifest_is_versioned_json()
    {
        var path = _temp.File("v.pixelsaurr");
        await _serializer.SaveAsync(ProjectSerializer.CreateSnapshot(new VectorDocument("V", Artboard.Presets[2])), path, TestContext.Current.CancellationToken);

        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry(ProjectFormat.ManifestEntry)!.Open());
        var json = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);

        Assert.Contains("\"format\": \"pixelsaurr\"", json, StringComparison.Ordinal);
        Assert.Contains($"\"formatVersion\": {ProjectFormat.VersionWithoutTitles}", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\": \"Vector\"", json, StringComparison.Ordinal);
        Assert.Contains("\"appVersion\": \"test\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Newer_format_version_fails_with_clear_error()
    {
        var bytes = Zip(("manifest.json", """{"format":"lienzo","formatVersion":99,"kind":"Raster"}"""));

        var ex = Assert.Throws<ProjectFormatException>(() => _serializer.Load(new MemoryStream(bytes), null, _temp.Path));

        Assert.Equal(ProjectError.UnsupportedVersion, ex.Error);
        Assert.Contains("99", ex.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not a zip at all", ProjectError.NotAProject)]
    [InlineData("zip-without-manifest", ProjectError.NotAProject)]
    [InlineData("zip-other-format", ProjectError.NotAProject)]
    [InlineData("zip-broken-json", ProjectError.CorruptManifest)]
    [InlineData("zip-missing-layer", ProjectError.MissingResource)]
    [InlineData("zip-corrupt-layer", ProjectError.CorruptResource)]
    public void Invalid_files_fail_with_specific_error(string kind, ProjectError expected)
    {
        const string RasterManifest = """{"format":"lienzo","formatVersion":1,"kind":"Raster","id":"00000000-0000-0000-0000-000000000001","title":"x","appVersion":"t","savedAt":"2026-01-01T00:00:00Z","raster":{"width":1,"height":1,"layers":[{"id":"00000000-0000-0000-0000-000000000002","name":"l","visible":true,"locked":false,"opacity":1,"blendMode":"Normal","image":"layers/a.png"}]}}""";
        var bytes = kind switch
        {
            "zip-without-manifest" => Zip(("other.txt", "x")),
            "zip-other-format" => Zip(("manifest.json", """{"format":"something","formatVersion":1}""")),
            "zip-broken-json" => Zip(("manifest.json", "{ not json")),
            "zip-missing-layer" => Zip(("manifest.json", RasterManifest)),
            "zip-corrupt-layer" => Zip(("manifest.json", RasterManifest), ("layers/a.png", "garbage")),
            _ => Encoding.UTF8.GetBytes(kind),
        };

        var ex = Assert.Throws<ProjectFormatException>(() => _serializer.Load(new MemoryStream(bytes), null, _temp.Path));

        Assert.Equal(expected, ex.Error);
    }

    [Fact]
    public async Task Failed_save_keeps_previous_file_intact()
    {
        var path = _temp.File("keep.pixelsaurr");
        var original = RasterDocument.CreateBlank("Original", 2, 2, "Background", null);
        await _serializer.SaveAsync(ProjectSerializer.CreateSnapshot(original), path, TestContext.Current.CancellationToken);
        var before = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);

        var failing = new ProjectSerializer(new ThrowingCodec(), "test");
        await Assert.ThrowsAsync<IOException>(() => failing.SaveAsync(ProjectSerializer.CreateSnapshot(original), path, TestContext.Current.CancellationToken));

        Assert.Equal(before, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(_temp.Path));
    }

    [Fact]
    public void Snapshot_is_isolated_from_later_edits()
    {
        var document = RasterDocument.CreateBlank("Photo", 2, 2, "Background", null);
        var snapshot = ProjectSerializer.CreateSnapshot(document);
        document.Layers[0].Pixels.Pixels[0] = 200;
        document.Title = "Changed";

        using var stream = new MemoryStream();
        _serializer.Write(snapshot, stream, null, ProjectFormat.FormatName, TestContext.Current.CancellationToken);
        stream.Position = 0;
        var loaded = Assert.IsType<RasterDocument>(_serializer.Load(stream, null, _temp.Path));

        Assert.Equal("Photo", loaded.Title);
        Assert.Equal(0, loaded.Layers[0].Pixels.Pixels[0]);
    }

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private sealed class ThrowingCodec : IRasterCodec
    {
        public byte[] EncodePng(PixelBuffer pixels) => throw new IOException("disk full");

        public PixelBuffer DecodePng(byte[] png) => throw new InvalidDataException();
    }
}
