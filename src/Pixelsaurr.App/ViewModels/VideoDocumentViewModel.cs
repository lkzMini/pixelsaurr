using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Imaging;
using Pixelsaurr.Media;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Library;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.App.ViewModels;

/// <summary>
/// Video editor: media library, viewer and timeline of one project. The viewer is driven by a <see cref="PreviewPlayer"/> that
/// decodes on its own thread; this view model only forwards seeks and shows the latest frame.
/// </summary>
public sealed partial class VideoDocumentViewModel : DocumentViewModel, IKeyInputHandler, IDisposable
{
    private static readonly int[] Divisors = [1, 2, 4];

    private readonly VideoDocument _document;
    private readonly AppServices _services;
    private readonly AudioPlaybackClock _audioClock;
    private readonly PreviewPlayer _player;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private PreviewFrame? _latestFrame;
    private int _framePosted;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _whileOpen;
    private bool _closed;

    public VideoDocumentViewModel(VideoDocument document, string embeddedMediaDirectory, IDialogService dialogs, AppServices services)
        : base(document, embeddedMediaDirectory, dialogs)
    {
        _document = document;
        _whileOpen = _lifetime.Token;
        _services = services;
        Rate = document.Settings.FrameRate;
        Viewport = new TimelineViewport { ClosestPixelsPerSecond = Rate.Value * TimelineViewport.PixelsPerFrameAtClosest };
        Viewport.SetHorizontalExtent(document.Duration, Viewport.Width);
        _audioClock = services.Media.CreateAudioClock();
        _player = services.Media.CreatePlayer(_audioClock);
        _player.FrameReady += OnFrameReady;
        _player.PlaybackEnded += (_, _) => PostToUi(OnPlaybackEnded);
        ResolutionIndex = Math.Max(0, Array.IndexOf(Divisors, services.Settings.PreviewResolutionDivisor));
        ApplyResolution();

        foreach (var media in document.Media.Where(m => m.Kind != MediaKind.Title))
        {
            media.PropertyChanged += OnMediaPropertyChanged;
            Library.Add(new MediaItemViewModel(media, Rate));
        }

        SyncTrackHeaders();
        InitializeRecording();
        InitializeHints();
        UpdateAudioTimeline();
        document.Tracks.CollectionChanged += (_, _) => SyncTrackHeaders();
        document.Media.CollectionChanged += (_, _) => SyncLibrary();
        document.TimelineChanged += (_, _) => OnTimelineChanged();
        Viewport.Changed += (_, _) => OnViewportChanged();
        _player.SetTimeline(PreviewTimeline.From(document));
        _ = LoadThumbnailsAsync();
    }

    /// <summary>Vertical scroll of the timeline tracks, bound to its scroll bar.</summary>
    public double TimelineScroll
    {
        get => Viewport.VerticalOffset;
        set => Viewport.ScrollVerticallyTo(value);
    }

    public double TimelineScrollMaximum => Viewport.MaxVerticalOffset;

    public double TimelineViewHeight => Viewport.ViewHeight;

    public bool CanScrollTimeline => Viewport.MaxVerticalOffset > 0;

    public bool CanScrollTimelineSideways => Viewport.CanScrollHorizontally;

    /// <summary>Where the track headers start, so that they follow the rows the timeline draws.</summary>
    public double TimelineHeaderTop => -Viewport.VerticalOffset;

    private void OnViewportChanged()
    {
        OnPropertyChanged(nameof(Viewport));
        OnPropertyChanged(nameof(TimelineScrollMaximum));
        OnPropertyChanged(nameof(TimelineViewHeight));
        OnPropertyChanged(nameof(TimelineScroll));
        OnPropertyChanged(nameof(TimelineHeaderTop));
        OnPropertyChanged(nameof(CanScrollTimeline));
        OnPropertyChanged(nameof(CanScrollTimelineSideways));
    }

    /// <summary>Raised (on the UI thread) when a new frame is ready to show; read <see cref="LatestFrame"/>.</summary>
    public event EventHandler? FrameChanged;

    /// <summary>Raised when clips, tracks or the selection changed and the timeline must be redrawn.</summary>
    public event EventHandler? TimelineChanged;

    public FrameRate Rate { get; }

    public TimelineViewport Viewport { get; }

    public ObservableCollection<MediaItemViewModel> Library { get; } = [];

    public ObservableCollection<Track> Tracks => _document.Tracks;

    public VideoDocument Project => _document;

    public PreviewFrame? LatestFrame => Volatile.Read(ref _latestFrame);

    public IReadOnlyList<string> ResolutionNames { get; } = [Loc["Viewer_ResFull"], Loc["Viewer_ResHalf"], Loc["Viewer_ResQuarter"]];

    public override string KindLabel => Loc["Doc_KindVideo"];

    public override string Summary => Loc.Format("Doc_VideoFormat", _document.Settings.Width, _document.Settings.Height, _document.Settings.FrameRate.Value.ToString("0.###", Loc.Culture));

    [ObservableProperty]
    public partial MediaItemViewModel? SelectedMedia { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimecodeText))]
    public partial MediaTime Playhead { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayButtonText), nameof(SpeedText))]
    public partial bool IsPlaying { get; set; }

    [ObservableProperty]
    public partial int ResolutionIndex { get; set; }

    /// <summary>Why the viewer shows no picture (missing file, no codec…), or empty.</summary>
    [ObservableProperty]
    public partial string ProblemText { get; set; } = string.Empty;

    public string TimecodeText => $"{Rate.Timecode(Playhead)}  /  {Rate.Timecode(_document.Duration)}";

    public string PlayButtonText => IsPlaying ? "⏸" : "▶";

    public string SpeedText => IsPlaying && _player.Speed != 1 ? $"{_player.Speed}×" : string.Empty;

    public bool HasMedia => Library.Count > 0;

    public PlaybackStats Stats => _player.Stats;

    public void ResetPlaybackStats() => _player.ResetStats();

    public void Dispose() => Close();

    public override void Close()
    {
        if (_closed)
        {
            return;
        }

        CloseRecording();
        CancelExport();
        _closed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        foreach (var media in _document.Media)
        {
            media.PropertyChanged -= OnMediaPropertyChanged;
        }

        _player.Dispose();
        _audioClock.Dispose();
    }

    partial void OnResolutionIndexChanged(int value)
    {
        ApplyResolution();
        _services.Settings.PreviewResolutionDivisor = Divisors[Math.Clamp(value, 0, Divisors.Length - 1)];
    }

    private void ApplyResolution() =>
        _player.SetResolution(Divisors[Math.Clamp(ResolutionIndex, 0, Divisors.Length - 1)], _services.Settings.PreviewHardwareDecoding);

    /// <summary>Called by the view about 30 times a second while visible: refreshes the playhead and the microphone meter.</summary>
    public void Tick()
    {
        if (_closed)
        {
            return;
        }

        if (_player.IsPlaying)
        {
            Playhead = _player.Position;
            OnPropertyChanged(nameof(SpeedText));
        }

        TickRecording();
    }

    /// <summary>Moves the playhead (snapped to a frame) and shows that frame.</summary>
    public void SeekTo(MediaTime time)
    {
        if (IsRecordingBusy)
        {
            return;
        }

        var end = MediaTime.Max(_document.Duration - Rate.FrameDuration, MediaTime.Zero);
        time = MediaTime.Clamp(Rate.SnapToFrame(time), MediaTime.Zero, end);
        Playhead = time;
        _player.Seek(time);
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsRecordingBusy)
        {
            StopRecording();
        }
        else if (IsPlaying)
        {
            Pause();
        }
        else
        {
            StartPlaying(1);
        }
    }

    [RelayCommand]
    private void Pause()
    {
        if (IsRecordingBusy)
        {
            StopRecording();
            return;
        }

        PausePlayback();
    }

    private void PausePlayback()
    {
        _player.Pause();
        IsPlaying = false;
        Playhead = _player.Position;
    }

    [RelayCommand]
    private void StepForward() => Step(1);

    [RelayCommand]
    private void StepBack() => Step(-1);

    [RelayCommand]
    private void GoToStart() => SeekTo(MediaTime.Zero);

    [RelayCommand]
    private void GoToEnd() => SeekTo(_document.Duration);

    /// <summary>L: play forward; again to double the speed (up to 4×). While going backwards it slows down first.</summary>
    [RelayCommand]
    private void PlayForward() => StartPlaying(IsPlaying && _player.Speed > 0 ? Math.Min(_player.Speed * 2, 4) : 1);

    /// <summary>J: play backwards; again to double the speed (up to 4×).</summary>
    [RelayCommand]
    private void PlayBackward() => StartPlaying(IsPlaying && _player.Speed < 0 ? Math.Max(_player.Speed * 2, -4) : -1);

    private void Step(int frames)
    {
        if (IsRecordingBusy)
        {
            return;
        }

        if (IsPlaying)
        {
            Pause();
        }

        SeekTo(Playhead + Rate.FrameDuration * frames);
    }

    private void StartPlaying(int speed)
    {
        if (IsRecordingBusy || _document.Duration == MediaTime.Zero)
        {
            return;
        }

        _player.Seek(Playhead);
        _player.Play(speed);
        IsPlaying = true;
    }

    private void OnPlaybackEnded()
    {
        IsPlaying = false;
        Playhead = _player.Position;
    }

    private void OnFrameReady(object? sender, PreviewFrame frame)
    {
        Volatile.Write(ref _latestFrame, frame);
        if (Interlocked.Exchange(ref _framePosted, 1) == 0)
        {
            PostToUi(() =>
            {
                Interlocked.Exchange(ref _framePosted, 0);
                ProblemText = LatestFrame is { Problem: { } problem } shown ? ProblemMessage(problem, shown.ProblemFile) : string.Empty;
                OnPropertyChanged(nameof(LatestFrame));
                FrameChanged?.Invoke(this, EventArgs.Empty);
            });
        }
    }

    private static string ProblemMessage(MediaError error, string? file)
    {
        var name = Path.GetFileName(file ?? string.Empty);
        return error switch
        {
            MediaError.FileNotFound => Loc.Format("Viewer_MissingFile", name),
            MediaError.CodecNotFound => Loc.Format("Viewer_NoCodec", name),
            MediaError.BackendUnavailable => Loc["Viewer_NoFFmpeg"],
            _ => Loc.Format("Viewer_CannotDecode", name),
        };
    }

    private void PostToUi(Action action)
    {
        if (_closed)
        {
            return;
        }

        if (_context is null)
        {
            action();
        }
        else
        {
            _context.Post(_ => action(), null);
        }
    }

    private void OnTimelineChanged()
    {
        UpdateAudioTimeline();
        _player.SetTimeline(PreviewTimeline.From(_document));
        Viewport.SetHorizontalExtent(_document.Duration, TimelineWidth);
        var end = MediaTime.Max(_document.Duration - Rate.FrameDuration, MediaTime.Zero);
        if (Playhead > end)
        {
            Playhead = end;
        }

        PruneSelection();
        OnClipPropertiesChanged();
        RefreshSilences();
        RaiseMarkers();
        RefreshSubtitles();
        OnPropertyChanged(nameof(TimecodeText));
        TimelineChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncLibrary()
    {
        for (var i = Library.Count - 1; i >= 0; i--)
        {
            if (!_document.Media.Contains(Library[i].Media))
            {
                var removed = Library[i].Media;
                removed.PropertyChanged -= OnMediaPropertyChanged;
                _waveforms.Remove(removed.Id);
                Library.RemoveAt(i);
            }
        }

        foreach (var media in _document.Media.Where(m => m.Kind != MediaKind.Title && Library.All(l => l.Media != m)))
        {
            media.PropertyChanged += OnMediaPropertyChanged;
            Library.Add(new MediaItemViewModel(media, Rate));
        }

        OnPropertyChanged(nameof(HasMedia));
    }

    /// <summary>Fills in thumbnails (and refreshed technical data) of the library from the cache, in the background.</summary>
    private async Task LoadThumbnailsAsync()
    {
        var analyzer = _services.Media.CreateAnalyzer();
        foreach (var item in Library.ToList())
        {
            if (item.IsMissing || _closed)
            {
                continue;
            }

            try
            {
                var analysis = await analyzer.AnalyzeAsync(item.Media.Path, _whileOpen);
                item.ThumbnailPath = analysis.ThumbnailPath;
                item.Media.Properties ??= analysis.Properties;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is MediaException or ImageException or IOException)
            {
                Log.Error($"Thumbnail of {item.Media.Path}", ex);
            }
        }
    }

    /// <summary>Imports files into the library (and, if asked, onto the timeline). Files that cannot be read are reported together at the end.</summary>
    public async Task ImportAsync(IReadOnlyList<string> paths, bool addToTimeline)
    {
        if (paths.Count == 0)
        {
            return;
        }

        var analyzer = _services.Media.CreateAnalyzer();
        var outcome = await RunBusyAsync(Loc["Library_Importing"], token => paths.Select(path =>
        {
            try
            {
                return (Path: path, Analysis: (MediaAnalysis?)analyzer.Analyze(path, token), Error: (Exception?)null);
            }
            catch (Exception ex) when (ex is MediaException or ImageException or IOException or UnauthorizedAccessException)
            {
                return (path, null, ex);
            }
        }).ToList());

        if (outcome is null)
        {
            return;
        }

        var failures = new List<string>();
        foreach (var (path, analysis, error) in outcome)
        {
            if (analysis is null)
            {
                Log.Error($"Importing {path}", error!);
                failures.Add(ImportFailure(error!, path));
                continue;
            }

            var media = _document.Media.FirstOrDefault(m => Core.Files.FilePaths.AreSame(m.Path, path));
            var steps = new List<IUndoableCommand>();
            if (media is null)
            {
                media = new MediaReference(analysis.Kind, path, properties: analysis.Properties);
                steps.Add(new InsertItemCommand<MediaReference>(_document.Media, _document.Media.Count, media, "Cmd_ImportMedia"));
            }

            if (addToTimeline)
            {
                steps.Add(new TimelineEditCommand(_document, TimelineEditor.AddMedia(_document, media), "Cmd_AddToTimeline"));
            }

            if (steps.Count > 0)
            {
                Execute(steps.Count == 1 ? steps[0] : new CompositeCommand("Cmd_ImportMedia", steps));
            }

            if (Library.FirstOrDefault(l => l.Media == media) is { } item)
            {
                item.ThumbnailPath = analysis.ThumbnailPath;
            }
        }

        if (failures.Count > 0)
        {
            await Dialogs.ShowMessageAsync(Loc["Error_ImportTitle"], string.Join("\n\n", failures));
        }
        else
        {
            StatusMessage = Loc.Format("Library_Imported", outcome.Count);
        }
    }

    private static string ImportFailure(Exception error, string path)
    {
        var name = Path.GetFileName(path);
        return error switch
        {
            MediaException { Error: MediaError.BackendUnavailable } => Loc["Viewer_NoFFmpeg"],
            MediaException { Error: MediaError.UnsupportedFormat } => Loc.Format("Error_MediaUnsupported", name),
            MediaException { Error: MediaError.CodecNotFound } => Loc.Format("Error_MediaNoCodec", name),
            _ => ErrorMessages.ForFile(error, path),
        };
    }

    [RelayCommand]
    private async Task Import() => await ImportAsync(await Dialogs.PickMediaFilesAsync(), addToTimeline: false);

    [RelayCommand]
    private void AddToTimeline(MediaItemViewModel? item)
    {
        item ??= SelectedMedia;
        if (item is null)
        {
            return;
        }

        var edit = TimelineEditor.AddMedia(_document, item.Media);
        Execute(new TimelineEditCommand(_document, edit, "Cmd_AddToTimeline"));
        SeekTo(Playhead);
    }

    [RelayCommand]
    private void RemoveMedia(MediaItemViewModel? item)
    {
        item ??= SelectedMedia;
        if (item is null)
        {
            return;
        }

        if (_document.Tracks.SelectMany(t => t.Clips).Any(c => c.MediaId == item.Media.Id))
        {
            StatusMessage = Loc.Format("Library_InUse", item.Name);
            return;
        }

        Execute(new RemoveItemCommand<MediaReference>(_document.Media, _document.Media.IndexOf(item.Media), "Cmd_RemoveMedia"));
    }

    [RelayCommand]
    private void AddVideoTrack()
    {
        var count = Tracks.Count(t => t.Kind == TrackKind.Video);
        var index = Tracks.ToList().FindLastIndex(t => t.Kind == TrackKind.Video) + 1;
        Execute(new InsertItemCommand<Track>(Tracks, index, new Track(TrackKind.Video, Loc.Format("Doc_VideoTrackN", count + 1)), "Doc_AddVideoTrack"));
    }

    [RelayCommand]
    private void AddAudioTrack()
    {
        var count = Tracks.Count(t => t.Kind == TrackKind.Audio);
        Execute(new InsertItemCommand<Track>(Tracks, Tracks.Count, new Track(TrackKind.Audio, Loc.Format("Doc_AudioTrackN", count + 1)), "Doc_AddAudioTrack"));
    }

    /// <summary>Offers to relink files that are not where the project left them. Called when a project is opened.</summary>
    public async Task OfferRelinkAsync()
    {
        var missing = _document.MissingMedia.Where(m => !m.IsEmbedded).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var result = await Dialogs.ShowDialogAsync(new RelinkViewModel(missing, Dialogs));
        if (result is null || result.NewPaths.Count == 0)
        {
            return;
        }

        var steps = new List<IUndoableCommand>();
        foreach (var (id, path) in result.NewPaths)
        {
            if (_document.FindMedia(id) is { } media)
            {
                steps.Add(new SetPropertyCommand<string>(media, nameof(MediaReference.Path), value => media.Path = value, media.Path, path, "Cmd_RelinkMedia"));
            }
        }

        if (steps.Count > 0)
        {
            Execute(new CompositeCommand("Cmd_RelinkMedia", steps));
            await LoadThumbnailsAsync();
        }
    }

    /// <summary>Plain keys for the viewer and timeline: Space, J/K/L, arrows, Home/End.</summary>
    void IKeyInputHandler.KeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None && e.KeyModifiers != KeyModifiers.Shift)
        {
            return;
        }

        var handled = true;
        switch (e.Key)
        {
            case Key.Space:
            case Key.K:
                if (e.Key == Key.K)
                {
                    Pause();
                }
                else
                {
                    TogglePlay();
                }

                break;
            case Key.L:
                PlayForward();
                break;
            case Key.J:
                PlayBackward();
                break;
            case Key.Right:
                Step(e.KeyModifiers == KeyModifiers.Shift ? 10 : 1);
                break;
            case Key.Left:
                Step(e.KeyModifiers == KeyModifiers.Shift ? -10 : -1);
                break;
            case Key.S when e.KeyModifiers == KeyModifiers.None:
                SplitAtPlayhead();
                break;
            case Key.Delete or Key.Back:
                if (e.KeyModifiers == KeyModifiers.Shift)
                {
                    RippleDeleteSelected();
                }
                else
                {
                    DeleteSelected();
                }

                break;
            case Key.M when e.KeyModifiers == KeyModifiers.None:
                ToggleMarker();
                break;
            case Key.OemComma:
                PreviousMarker();
                break;
            case Key.OemPeriod:
                NextMarker();
                break;
            case Key.Home:
                GoToStart();
                break;
            case Key.End:
                GoToEnd();
                break;
            default:
                handled = false;
                break;
        }

        e.Handled = handled;
    }
}
