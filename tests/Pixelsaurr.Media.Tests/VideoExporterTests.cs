using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Audio.Enhancement;
using Pixelsaurr.Media.Export;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.Media.Tests;

/// <summary>Exports short timelines with the real ffmpeg and checks the files against what the preview shows and plays.</summary>
public sealed class VideoExporterTests : IClassFixture<VideoExporterTests.ExportMedia>, IDisposable
{
    private const int Width = 320;
    private const int Height = 180;
    private static readonly FrameRate Rate = FrameRate.Fps25;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pixelsaurr-export-" + Guid.NewGuid().ToString("N"));
    private readonly FFmpegMediaBackend _backend = new();
    private readonly FakeStills _stills = new(Photo());
    private readonly UnfinishedExports _unfinished;
    private readonly List<string> _log = [];
    private readonly string _output;
    private readonly string _movie;
    private readonly string _voice;

    public VideoExporterTests(ExportMedia media)
    {
        _output = Path.Combine(_root, "output");
        Directory.CreateDirectory(_output);
        _unfinished = new UnfinishedExports(Path.Combine(_root, "notes"));
        (_movie, _voice) = (media.Movie, media.Voice);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static MediaTime Frames(int count) => Rate.FrameToTime(count);

    private VideoExporter Exporter(Func<ExportSettings, IReadOnlyList<VideoEncoder>>? encoders = null) =>
        new(_backend, _stills, _unfinished, m => { lock (_log) { _log.Add(m); } }) { Encoders = encoders ?? VideoEncoders.For };

    private Task<ExportResult> Export(
        ExportSource source, ExportSettings settings, string name, VideoExporter? exporter = null, IProgress<ExportProgress>? progress = null, CancellationToken? token = null) =>
        (exporter ?? Exporter()).ExportAsync(
            source, settings, FFmpegExecutable.Detect()!, Path.Combine(_output, name), Path.Combine(_root, "temporary"), progress, token ?? Token);

    private static ExportSettings Software(ExportFormat format = ExportFormat.Mp4, int width = Width, int height = Height, ExportQuality quality = ExportQuality.Best) =>
        new(format, width, height, Rate, quality, UseHardware: false);

    /// <summary>
    /// Four seconds: the movie dissolving into a later part of itself, a photo that fades from white, a hole, and the
    /// movie again fading to black; with its sound at half volume, a voice that fades in, and rows that are muted.
    /// </summary>
    private (VideoDocument Document, AudioTimeline Audio) Project()
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(Width, Height, Rate), "V1", "A1");
        var movie = Media(document, MediaKind.Video, _movie);
        var voice = Media(document, MediaKind.Audio, _voice);
        var photo = new MediaReference(MediaKind.Image, "/photo.png");
        document.Media.Add(photo);
        document.Tracks[0].Clips =
        [
            Clip(movie, 0, 5, 30),
            Clip(movie, 30, 60, 20) with { TransitionIn = new Transition(TransitionKind.CrossDissolve, Frames(10)) },
            Clip(photo, 50, 0, 20) with { TransitionIn = new Transition(TransitionKind.FadeWhite, Frames(8)) },
            Clip(movie, 75, 0, 25) with { TransitionOut = new Transition(TransitionKind.FadeBlack, Frames(10)) },
        ];
        document.Tracks[1].Clips = [Clip(movie, 0, 5, 30) with { Volume = 0.5 }];
        var voiceTrack = new Track(TrackKind.Audio, "Voice") { Volume = 0.8, Enhancement = AudioEnhancement.Voice };
        voiceTrack.Clips = [Clip(voice, 10, 5, 80) with { FadeIn = Frames(10), FadeOut = Frames(20) }];
        document.Tracks.Add(voiceTrack);
        var muted = new Track(TrackKind.Audio, "Muted") { IsMuted = true };
        muted.Clips = [Clip(movie, 0, 0, 100)];
        document.Tracks.Add(muted);
        var profile = AudioProfile.Analyze(() => _backend.OpenAudio(_voice), Token);
        return (document, AudioTimeline.From(document, profileOf: _ => profile));
    }

    private MediaReference Media(VideoDocument document, MediaKind kind, string path)
    {
        var media = new MediaReference(kind, path, properties: _backend.Probe(path).ToProperties());
        document.Media.Add(media);
        return media;
    }

    private static Clip Clip(MediaReference media, int start, int sourceIn, int frames) =>
        new(Guid.NewGuid(), media.Id, Frames(start), Frames(sourceIn), Frames(frames));

    private static VideoFrame Photo()
    {
        var pixels = new byte[Width * Height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (0x40, 0x90, 0xD0, 255);
        }

        return new VideoFrame(Width, Height, Width * 4, pixels, MediaTime.Zero);
    }

    private static double Difference(byte[] a, byte[] b)
    {
        Assert.Equal(a.Length, b.Length);
        long sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += i % 4 == 3 ? 0 : Math.Abs(a[i] - b[i]);
        }

        return sum / (a.Length * 0.75);
    }

    /// <summary>Every picture of the file next to the one the viewer shows at that moment.</summary>
    private void AssertLooksLikeThePreview(string file, PreviewTimeline timeline, double tolerance)
    {
        using var composer = new FrameComposer(_backend, _stills, 0);
        using var decoder = _backend.OpenVideo(file, new VideoDecodeOptions());
        var count = 0;
        while (decoder.ReadNextFrame(Token) is { } exported)
        {
            var time = Frames(count);
            Assert.InRange(exported.Timestamp.TotalSeconds, time.TotalSeconds - 0.002, time.TotalSeconds + 0.002);
            var shown = composer.FrameAt(timeline, time, Width, Height, Token)?.Pixels ?? new byte[Width * Height * 4];
            var difference = Difference(shown, exported.Pixels);
            Assert.True(difference < tolerance, $"frame {count} is off by {difference:0.0}");
            count++;
        }

        Assert.Equal(100, count);
    }

    /// <summary>The sound of the file, sample by sample, next to what the mixer plays; also catches it being early or late.</summary>
    private void AssertSoundsLikeThePreview(string file, AudioTimeline audio, double minimumLikeness)
    {
        const int Frames = 4 * AudioFormat.SampleRate;
        var expected = new float[Frames * 2];
        using (var mixer = new AudioMixer(audio, _backend.OpenAudio))
        {
            var block = new float[1024 * 2];
            for (var at = 0; at < Frames; at += 1024)
            {
                var count = Math.Min(1024, Frames - at);
                mixer.MixInto(at, count, block, Token);
                Array.Copy(block, 0, expected, at * 2, count * 2);
            }
        }

        var actual = new float[Frames * 2];
        using var decoder = _backend.OpenAudio(file);
        var filled = 0;
        while (decoder.ReadNext(Token) is { } read)
        {
            var count = Math.Min(read.Samples.Length, actual.Length - filled);
            Array.Copy(read.Samples, 0, actual, filled, count);
            filled += count;
        }

        Assert.True(filled > actual.Length * 0.99, $"only {filled} samples");

        // The clock of a WebM file counts milliseconds, so its sound can be told to start up to one early or late.
        const int Millisecond = AudioFormat.SampleRate / 1000;
        var (likeness, loudness) = Enumerable.Range(-Millisecond, (2 * Millisecond) + 1).Select(shift => Alike(expected, actual, shift)).MaxBy(a => a.Likeness);
        Assert.InRange(loudness, 0.93, 1.07);
        Assert.True(likeness > minimumLikeness, $"likeness {likeness:0.0000}");
    }

    private static (double Likeness, double Loudness) Alike(float[] expected, float[] actual, int shift)
    {
        double cross = 0, a = 0, b = 0;
        for (var i = 200; i < expected.Length - 200; i++)
        {
            var other = actual[i + (shift * 2)];
            cross += expected[i] * other;
            a += expected[i] * expected[i];
            b += other * other;
        }

        Assert.True(a > 100, "the sample is silent");
        return (cross / Math.Sqrt(a * b), b / a);
    }

    private void AssertNothingLeft(params string[] files)
    {
        Assert.Equal(files.Order(), Directory.EnumerateFileSystemEntries(_output).Select(f => Path.GetFileName(f)).Order());
        Assert.True(!Directory.Exists(Path.Combine(_root, "temporary")) || !Directory.EnumerateFiles(Path.Combine(_root, "temporary")).Any());
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "notes")));
    }

    [Theory]
    [InlineData(ExportFormat.Mp4, "h264", "aac", 3.0)]
    [InlineData(ExportFormat.WebM, "vp9", "opus", 4.0)]
    public async Task A_video_looks_and_sounds_like_the_preview(ExportFormat format, string videoCodec, string audioCodec, double tolerance)
    {
        var (document, audio) = Project();
        var source = ExportSource.From(document, audio);
        var name = "video" + ExportSettings.Extension(format);
        var progress = new Recorder();

        var result = await Export(source, Software(format), name, progress: progress);

        var file = Path.Combine(_output, name);
        var info = _backend.Probe(file);
        Assert.Equal((videoCodec, audioCodec), (info.VideoStreams[0].Codec, info.AudioStreams[0].Codec));
        Assert.Equal((Width, Height, Rate), (info.VideoStreams[0].Width, info.VideoStreams[0].Height, info.VideoStreams[0].FrameRate));
        Assert.InRange(info.Duration.TotalSeconds, 3.99, 4.05);
        AssertLooksLikeThePreview(file, source.Picture, tolerance);
        AssertSoundsLikeThePreview(file, audio, 0.98);
        Assert.Empty(result.UnreadableFiles);
        Assert.False(result.UsedHardware);
        AssertNothingLeft(name);
        Assert.Contains(progress.Steps, p => p.Stage == ExportStage.Sound);
        Assert.Contains(progress.Steps, p => p.Stage == ExportStage.Picture);
        Assert.Equal(progress.Steps.Select(p => p.Fraction).Order(), progress.Steps.Select(p => p.Fraction));
    }

    [Theory]
    [InlineData(ExportFormat.Mp3, "mp3float", 0.98)]
    [InlineData(ExportFormat.Wav, "pcm_s16le", 0.9999)]
    public async Task Only_the_sound_can_be_exported(ExportFormat format, string codec, double likeness)
    {
        var (document, audio) = Project();
        var name = "sound" + ExportSettings.Extension(format);

        await Export(ExportSource.From(document, audio), Software(format), name);

        var info = _backend.Probe(Path.Combine(_output, name));
        Assert.False(info.HasVideo);
        Assert.StartsWith(info.AudioStreams[0].Codec, codec, StringComparison.Ordinal);
        AssertSoundsLikeThePreview(Path.Combine(_output, name), audio, likeness);
        AssertNothingLeft(name);
    }

    [Fact]
    public async Task Solo_is_respected_and_a_silent_project_has_no_sound_at_all()
    {
        var (document, _) = Project();
        document.Tracks[1].IsSolo = true;
        var solo = AudioTimeline.From(document);
        await Export(ExportSource.From(document, solo), Software(ExportFormat.Wav), "solo.wav");
        AssertSoundsLikeThePreview(Path.Combine(_output, "solo.wav"), solo, 0.9999);

        document.Tracks[1].IsMuted = true;
        var silent = ExportSource.From(document, AudioTimeline.From(document));
        await Export(silent, Software(), "silent.mp4");
        Assert.False(_backend.Probe(Path.Combine(_output, "silent.mp4")).HasAudio);
        var error = await Assert.ThrowsAsync<ExportException>(() => Export(silent, Software(ExportFormat.Mp3), "silent.mp3"));
        Assert.Equal(ExportError.NothingToExport, error.Error);
        AssertNothingLeft("solo.wav", "silent.mp4");
    }

    [Fact]
    public async Task Whatever_encoder_this_computer_has_gives_the_same_picture()
    {
        var (document, audio) = Project();
        var source = ExportSource.From(document, audio);

        var result = await Export(source, Software() with { UseHardware = true }, "any.mp4");

        TestContext.Current.TestOutputHelper?.WriteLine($"encoder: {result.Encoder}\n{string.Join('\n', _log)}");
        AssertLooksLikeThePreview(Path.Combine(_output, "any.mp4"), source.Picture, 4);
        AssertSoundsLikeThePreview(Path.Combine(_output, "any.mp4"), audio, 0.98);
    }

    [Fact]
    public async Task A_graphics_card_that_fails_hands_over_to_the_software()
    {
        var (document, audio) = Project();
        var source = ExportSource.From(document, audio);
        var works = VideoEncoders.For(Software())[0];
        var missing = works with { Name = "h264_imaginary", IsHardware = true };
        var broken = works with { IsHardware = true, Options = _ => ["-preset", "nonsense"] };
        var runs = 0;
        // Passes the test and then dies on the real thing.
        var fragile = works with { IsHardware = true, Options = s => runs++ == 0 ? works.Options(s) : ["-preset", "nonsense"] };

        var result = await Export(source, Software(), "fallback.mp4", Exporter(_ => [missing, broken, fragile, works]));

        Assert.Equal(("libx264", false), (result.Encoder, result.UsedHardware));
        Assert.Equal(2, runs);
        Assert.Contains(_log, m => m.Contains("does not work here", StringComparison.Ordinal));
        Assert.Contains(_log, m => m.Contains("going on with the next", StringComparison.Ordinal));
        AssertLooksLikeThePreview(Path.Combine(_output, "fallback.mp4"), source.Picture, 3);
        AssertNothingLeft("fallback.mp4");
    }

    [Fact]
    public async Task Cancelling_leaves_nothing_and_keeps_the_file_that_was_there()
    {
        var (document, audio) = Project();
        document.Tracks[0].Clips = [.. document.Tracks[0].Clips, Clip(document.Media[2], 100, 0, 5000)];
        var source = ExportSource.From(document, audio);
        await File.WriteAllTextAsync(Path.Combine(_output, "mine.mp4"), "older", Token);
        foreach (var stage in new[] { ExportStage.Sound, ExportStage.Picture })
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var progress = new Recorder(p =>
            {
                if (p.Stage == stage && p.Fraction > 0)
                {
                    cancellation.Cancel();
                }
            });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => Export(source, Software(), "mine.mp4", progress: progress, token: cancellation.Token));

            Assert.Equal("older", await File.ReadAllTextAsync(Path.Combine(_output, "mine.mp4"), Token));
            AssertNothingLeft("mine.mp4");
        }
    }

    [Fact]
    public async Task A_failure_says_what_happened_and_leaves_nothing()
    {
        var (document, audio) = Project();
        var source = ExportSource.From(document, audio);
        var works = VideoEncoders.For(Software())[0];
        var broken = works with { Options = _ => ["-preset", "nonsense"] };

        var failed = await Assert.ThrowsAsync<ExportException>(() => Export(source, Software(), "a.mp4", Exporter(_ => [broken])));
        Assert.Equal(ExportError.EncodingFailed, failed.Error);
        Assert.Contains("nonsense", failed.Detail, StringComparison.Ordinal);

        var missing = await Assert.ThrowsAsync<ExportException>(() => Export(source, Software(), "a.mp4", Exporter(_ => [works with { Name = "none" }])));
        Assert.Equal(ExportError.EncoderMissing, missing.Error);

        var absent = await Assert.ThrowsAsync<ExportException>(() => Exporter().ExportAsync(
            source, Software(), Path.Combine(_root, "no-ffmpeg"), Path.Combine(_output, "a.mp4"), _root, cancellationToken: Token));
        Assert.Equal(ExportError.FfmpegMissing, absent.Error);

        await Assert.ThrowsAnyAsync<IOException>(() => Export(source, Software(), Path.Combine("nowhere", "a.mp4")));
        AssertNothingLeft();
    }

    [Fact]
    public async Task A_file_of_the_project_is_never_written_over()
    {
        var (document, audio) = Project();
        var before = await File.ReadAllBytesAsync(_movie, Token);

        var error = await Assert.ThrowsAsync<ExportException>(() => Exporter().ExportAsync(
            ExportSource.From(document, audio), Software(), FFmpegExecutable.Detect()!, _movie, _root, cancellationToken: Token));

        Assert.Equal(ExportError.DestinationInUse, error.Error);
        Assert.Equal(before, await File.ReadAllBytesAsync(_movie, Token));
    }

    [Fact]
    public async Task Another_size_and_rate_keep_the_shape_the_length_and_the_colours()
    {
        // A photo of a different shape than the project, scaled up: bands at the sides and its own colour in the middle.
        var square = new VideoFrame(90, 90, 360, Photo().Pixels[..(90 * 360)], MediaTime.Zero);
        var document = VideoDocument.CreateBlank("T", new VideoSettings(Width, Height, Rate), "V1", "A1");
        var photo = new MediaReference(MediaKind.Image, "/square.png");
        document.Media.Add(photo);
        document.Tracks[0].Clips = [Clip(photo, 0, 0, 25)];
        var exporter = new VideoExporter(_backend, new FakeStills(square), _unfinished);

        await Export(ExportSource.From(document, AudioTimeline.Empty), Software(width: 640, height: 360) with { Rate = FrameRate.Fps60 }, "big.mp4", exporter);

        using var decoder = _backend.OpenVideo(Path.Combine(_output, "big.mp4"), new VideoDecodeOptions());
        var frames = new List<VideoFrame>();
        while (decoder.ReadNextFrame(Token) is { } frame)
        {
            frames.Add(frame);
        }

        Assert.Equal(60, frames.Count);
        Assert.Equal((640, 360), (frames[0].Width, frames[0].Height));
        AssertColour(0, 0, 0, 100, 180);
        AssertColour(0x40, 0x90, 0xD0, 320, 180);
        AssertColour(0x40, 0x90, 0xD0, 150, 180);
        AssertColour(0, 0, 0, 540, 180);

        void AssertColour(int blue, int green, int red, int x, int y)
        {
            var at = (y * frames[0].Stride) + (x * 4);
            Assert.InRange(frames[0].Pixels[at], blue - 4, blue + 4);
            Assert.InRange(frames[0].Pixels[at + 1], green - 4, green + 4);
            Assert.InRange(frames[0].Pixels[at + 2], red - 4, red + 4);
        }
    }

    [Fact]
    public async Task A_title_only_project_exports_what_the_preview_shows()
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(Width, Height, Rate), "V1", "A1");
        var media = new MediaReference(MediaKind.Title, string.Empty);
        document.Media.Add(media);
        document.Tracks[0].Clips =
        [
            new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.Zero, Frames(25))
            {
                Title = new TitleSettings
                {
                    Text = "TITLE",
                    FontSize = 64,
                    Color = RgbaColor.White,
                    Shadow = true,
                    Border = true,
                    BorderColor = RgbaColor.Black,
                    BorderWidth = 2,
                    X = 0.5,
                    Y = 0.5,
                },
                FadeIn = Frames(5),
                FadeOut = Frames(5),
            },
        ];
        document.RaiseTimelineChanged();
        var source = ExportSource.From(document, AudioTimeline.Empty);

        var result = await Export(source, Software(), "title.mp4");

        Assert.Empty(source.Files);
        Assert.Empty(result.UnreadableFiles);
        using var composer = new FrameComposer(_backend, _stills, 0);
        using var decoder = _backend.OpenVideo(Path.Combine(_output, "title.mp4"), new VideoDecodeOptions());
        var count = 0;
        var bright = 0;
        while (decoder.ReadNextFrame(Token) is { } exported)
        {
            var time = Frames(count);
            var shown = composer.FrameAt(source.Picture, time, Width, Height, Token)!.Pixels;
            if (count == 12)
            {
                bright = shown.Count(b => b > 128);
            }

            var difference = Difference(shown, exported.Pixels);
            Assert.True(difference < 6, $"frame {count} is off by {difference:0.0}");
            count++;
        }

        Assert.Equal(25, count);
        Assert.True(bright > 100, $"the title was missing from the exported frame ({bright})");
        AssertNothingLeft("title.mp4");
    }

    [Fact]
    public async Task A_title_over_a_picture_is_the_same_in_the_viewer_at_any_resolution_and_in_the_file()
    {
        var photo = new MediaReference(MediaKind.Image, "/photo.png");
        var words = new MediaReference(MediaKind.Title, string.Empty);
        var document = VideoDocument.CreateBlank("T", new VideoSettings(Width, Height, Rate), "V1", "A1");
        document.Media.Add(photo);
        document.Media.Add(words);
        document.Tracks[0].Clips = [Clip(photo, 0, 0, 10)];
        var title = new TitleSettings { Text = "Two lines\nof words", FontSize = 40, Shadow = true, Border = true, X = 0.3, Y = 0.7 };
        document.Tracks.Insert(1, new Track(TrackKind.Video, "V2") { Clips = [new Clip(Guid.NewGuid(), words.Id, MediaTime.Zero, MediaTime.Zero, Frames(10)) { Title = title }] });
        document.RaiseTimelineChanged();
        var source = ExportSource.From(document, AudioTimeline.Empty);

        await Export(source, Software(), "over.mp4");

        using var composer = new FrameComposer(_backend, _stills, 0);
        using var decoder = _backend.OpenVideo(Path.Combine(_output, "over.mp4"), new VideoDecodeOptions());
        var count = 0;
        while (decoder.ReadNextFrame(Token) is { } exported)
        {
            var shown = composer.FrameAt(source.Picture, Frames(count), Width, Height, Token)!.Pixels;
            var difference = Difference(shown, exported.Pixels);
            Assert.True(difference < 4, $"frame {count} is off by {difference:0.0}");
            count++;
        }

        Assert.Equal(10, count);
        var full = InkBox(composer.FrameAt(source.Picture, Frames(5), Width, Height, Token)!);
        foreach (var divisor in new[] { 2, 4 })
        {
            var small = InkBox(composer.FrameAt(source.Picture, Frames(5), Width / divisor, Height / divisor, Token)!);
            Assert.InRange(small.Left * divisor, full.Left - 6, full.Left + 6);
            Assert.InRange(small.Top * divisor, full.Top - 6, full.Top + 6);
            Assert.InRange(small.Right * divisor, full.Right - 6, full.Right + 6);
            Assert.InRange(small.Bottom * divisor, full.Bottom - 6, full.Bottom + 6);
        }
    }

    /// <summary>Where the title is: everything that is not the colour of the picture behind it (see <see cref="Photo"/>).</summary>
    private static (int Left, int Top, int Right, int Bottom) InkBox(VideoFrame frame)
    {
        var (left, top, right, bottom) = (int.MaxValue, int.MaxValue, -1, -1);
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var at = (y * frame.Stride) + (x * 4);
                if (Math.Abs(frame.Pixels[at] - 0x40) + Math.Abs(frame.Pixels[at + 1] - 0x90) + Math.Abs(frame.Pixels[at + 2] - 0xD0) > 90)
                {
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1));
                }
            }
        }

        Assert.True(right > left, "no title");
        return (left, top, right, bottom);
    }

    [Fact]
    public async Task Files_that_cannot_be_read_come_out_black_or_silent_and_are_named()
    {
        var (document, audio) = Project();
        var source = ExportSource.From(document, audio);
        var gone = Path.Combine(_root, "gone.wav");
        source = source with { Audio = Renamed(document, audio, _voice, gone) };
        var exporter = new VideoExporter(_backend, new FakeStills(_ => throw new ArgumentException("broken")), _unfinished);

        var result = await Export(source, Software(), "holes.mp4", exporter);

        Assert.Equal(new[] { "/photo.png", gone }.Order(StringComparer.Ordinal), result.UnreadableFiles.Order(StringComparer.Ordinal));
        using var decoder = _backend.OpenVideo(Path.Combine(_output, "holes.mp4"), new VideoDecodeOptions());
        Assert.InRange(decoder.FrameAt(Frames(60), Token)!.Pixels[0], 0, 2);
    }

    [Theory]
    [InlineData(1920, 1080, 1080, 1920, 1080)]
    [InlineData(1920, 1080, 720, 1280, 720)]
    [InlineData(1080, 1920, 1080, 1080, 1920)]
    [InlineData(1440, 1080, 720, 960, 720)]
    [InlineData(2560, 1080, 1080, 1920, 810)]
    [InlineData(1080, 1080, 720, 720, 720)]
    [InlineData(641, 361, null, 640, 360)]
    public void Sizes_keep_the_shape_of_the_project(int width, int height, int? shortSide, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), ExportSettings.SizeFor(width, height, shortSide));

    [Fact]
    public void What_a_crash_left_halfway_is_deleted_at_the_next_start_and_nothing_else()
    {
        var notes = Path.Combine(_root, "notes");
        Directory.CreateDirectory(notes);
        var (part, precious, running) = (Path.Combine(_output, ".video.part"), Path.Combine(_output, "precious.mp4"), Path.Combine(_output, ".other.part"));
        foreach (var file in new[] { part, precious, running })
        {
            File.WriteAllText(file, "x");
        }

        File.WriteAllLines(Path.Combine(notes, "dead.export"), [part, precious]);
        using (_unfinished.Begin(running))
        {
            new UnfinishedExports(notes).CleanUp();

            Assert.False(File.Exists(part));
            Assert.True(File.Exists(precious));
            Assert.True(File.Exists(running));
        }

        Assert.False(File.Exists(running));
        Assert.Empty(Directory.EnumerateFiles(notes));
    }

    private static AudioTimeline Renamed(VideoDocument document, AudioTimeline audio, string from, string to)
    {
        document.Media.Single(m => m.Path == from).Path = to;
        var profile = audio.Tracks.SelectMany(t => t.Clips).Select(c => c.Processing?.Profile).First(p => p is not null);
        return AudioTimeline.From(document, profileOf: _ => profile);
    }

    public sealed class ExportMedia : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("pixelsaurr-export-media-").FullName;

        public ExportMedia()
        {
            Movie = Path.Combine(_directory, "movie.mp4");
            Voice = Path.Combine(_directory, "voice.wav");
            SampleMedia.Run($"-f lavfi -i testsrc2=size={Width}x{Height}:rate=25:duration=4 -f lavfi -i sine=frequency=300:duration=4:sample_rate=48000 "
                + $"-c:v libx264 -crf 10 -pix_fmt yuv420p -c:a aac -shortest \"{Movie}\"");
            // Bursts over a soft hiss, so that "improve voice" has something to do and any delay shows.
            SampleMedia.Run("-f lavfi -i \"sine=frequency=500:duration=4:sample_rate=48000,volume='if(lt(mod(t,0.7),0.35),2,0)':eval=frame\" "
                + $"-f lavfi -i anoisesrc=amplitude=0.01:duration=4:sample_rate=48000:seed=5 -filter_complex amix=inputs=2:normalize=0 -ac 2 \"{Voice}\"");
        }

        public string Movie { get; }

        public string Voice { get; }

        public void Dispose() => Directory.Delete(_directory, recursive: true);
    }

    private sealed class Recorder(Action<ExportProgress>? also = null) : IProgress<ExportProgress>
    {
        private readonly List<ExportProgress> _steps = [];

        public IReadOnlyList<ExportProgress> Steps
        {
            get
            {
                lock (_steps)
                {
                    return [.. _steps];
                }
            }
        }

        public void Report(ExportProgress value)
        {
            lock (_steps)
            {
                _steps.Add(value);
            }

            also?.Invoke(value);
        }
    }
}
