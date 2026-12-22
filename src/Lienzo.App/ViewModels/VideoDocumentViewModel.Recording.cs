using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lienzo.App.Services;
using Lienzo.Core.Commands;
using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;
using Lienzo.Media.Audio;
using Lienzo.Media.Recording;

namespace Lienzo.App.ViewModels;

public enum RecordingState
{
    Idle,
    Countdown,
    Recording,
}

/// <summary>What the meter says about the microphone over the last moment.</summary>
public enum MicrophoneLevel
{
    Silent,
    Low,
    Good,
    TooLoud,
}

/// <summary>The clip the timeline draws while a take is being made: <see cref="Peaks"/> grows as it is recorded.</summary>
public sealed record LiveTake(
    Track Track, MediaTime Start, MediaTime Duration, bool IsRecording, string Label, IReadOnlyList<(float Min, float Max)> Peaks);

/// <summary>
/// Voice-over recording (docs/DECISIONS.md D-031). Recording arms the voice track by itself, plays the timeline from the
/// playhead and adds the take as one undoable clip when it stops. Arming by hand opens the microphone to check its level.
/// </summary>
public sealed partial class VideoDocumentViewModel
{
    private const double MeterFloorDecibels = -60;
    private const double MeterFall = 0.85;
    private const int MeterHoldTicks = 45;
    private const double SilentBelowDecibels = -50;
    private const double LowBelowDecibels = -30;
    private const double LoudAboveDecibels = -1;

    private static readonly int[] Countdowns = [0, 3, 5];

    private readonly List<MediaReference> _takes = [];
    private VoiceRecorder? _recorder;
    private Task _microphone = Task.CompletedTask;
    private int _microphoneVersion;
    private CancellationTokenSource? _countdown;
    private MediaTime _recordStart;
    private bool _checkingMicrophone;
    private double _heldPeak;
    private int _heldTicks;
    private bool _inputClipped;
    private List<(float Min, float Max)> _livePeaks = [];
    private string _countdownLabel = string.Empty;

    public Track? ArmedTrack { get; private set; }

    public bool IsArmed => ArmedTrack is not null;

    /// <summary>Completes when the microphone of the armed track is open (or could not be opened).</summary>
    public Task MicrophoneReady => _microphone;

    public ObservableCollection<Choice<string?>> InputDevices { get; } = [];

    public IReadOnlyList<string> CountdownNames { get; } = [.. Countdowns.Select(s => $"{s} s")];

    [ObservableProperty]
    public partial Choice<string?>? SelectedInputDevice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRecordingBusy), nameof(RecordButtonText), nameof(IsMicrophoneOn))]
    public partial RecordingState RecordingState { get; set; }

    [ObservableProperty]
    public partial string RecordStatus { get; set; } = string.Empty;

    /// <summary>Level of the microphone on a decibel scale, 0 to 1.</summary>
    [ObservableProperty]
    public partial double InputLevel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelText))]
    public partial MicrophoneLevel Level { get; set; }

    public string LevelText => Level switch
    {
        MicrophoneLevel.Silent => Loc["Level_Silent"],
        MicrophoneLevel.Low => Loc["Level_Low"],
        MicrophoneLevel.Good => Loc["Level_Good"],
        _ => Loc[_inputClipped ? "Level_Distorted" : "Level_TooLoud"],
    };

    /// <summary>The clip being recorded, or about to be; null otherwise.</summary>
    [ObservableProperty]
    public partial LiveTake? LiveTake { get; set; }

    /// <summary>The microphone is open (to check it, or because a row is set to record), so the recording bar shows.</summary>
    public bool IsMicrophoneOn
    {
        get => IsArmed || _checkingMicrophone || IsRecordingBusy;
        set
        {
            if (value == IsMicrophoneOn || IsRecordingBusy)
            {
                OnPropertyChanged();
                return;
            }

            _checkingMicrophone = value;
            if (value)
            {
                _microphone = OpenMicrophoneAsync();
            }
            else
            {
                if (IsArmed)
                {
                    Disarm();
                }

                ReleaseMicrophone();
                RecordStatus = string.Empty;
            }

            OnPropertyChanged();
        }
    }

    public double InputVolumePercent
    {
        get => _services.Settings.RecordInputGainPercent;
        set
        {
            var percent = (int)Math.Clamp(Math.Round(value), 0, 300);
            if (percent == _services.Settings.RecordInputGainPercent)
            {
                return;
            }

            _services.Settings.RecordInputGainPercent = percent;
            _services.SaveSettings();
            if (_recorder is { } recorder)
            {
                recorder.Gain = percent / 100.0;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(InputVolumeText));
        }
    }

    public string InputVolumeText => $"{InputVolumePercent:0} %";

    /// <summary>Counting down or recording: the transport only stops.</summary>
    public bool IsRecordingBusy => RecordingState != RecordingState.Idle;

    public string RecordButtonText => Loc[IsRecordingBusy ? "Record_Stop" : "Record_Start"];

    public int CountdownIndex
    {
        get => Math.Max(0, Array.IndexOf(Countdowns, _services.Settings.RecordCountdownSeconds));
        set
        {
            if (value >= 0 && value < Countdowns.Length)
            {
                _services.Settings.RecordCountdownSeconds = Countdowns[value];
                _services.SaveSettings();
                OnPropertyChanged();
            }
        }
    }

    public bool MuteOtherTracks
    {
        get => _services.Settings.RecordMutesOtherTracks;
        set
        {
            _services.Settings.RecordMutesOtherTracks = value;
            _services.SaveSettings();
            OnPropertyChanged();
        }
    }

    public decimal? LatencyMilliseconds
    {
        get => _services.Settings.RecordLatencyMilliseconds;
        set
        {
            if (value is { } milliseconds)
            {
                _services.Settings.RecordLatencyMilliseconds = (int)Math.Clamp(milliseconds, -500, 500);
                _services.SaveSettings();
                OnPropertyChanged();
            }
        }
    }

    public override void FinishPendingWork() => StopRecording();

    public void SetArmed(Track track, bool armed)
    {
        if (armed == (ArmedTrack == track) || (armed && track.Kind != TrackKind.Audio))
        {
            return;
        }

        StopRecording();
        ArmedTrack = armed ? track : null;
        _document.VoiceTrackId = armed ? track.Id : _document.VoiceTrackId;
        ArmingChanged();
        if (!armed)
        {
            ReleaseMicrophone();
        }
        else if (_recorder is null)
        {
            _microphone = OpenMicrophoneAsync();
        }
    }

    /// <summary>Shows the take where it will land, from the moment Record is pressed.</summary>
    private void ShowLiveTake(string label, bool recording, MediaTime duration)
    {
        if (ArmedTrack is { } track)
        {
            LiveTake = new LiveTake(track, _recordStart, duration, recording, label, _livePeaks);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleRecording()
    {
        if (IsRecordingBusy)
        {
            StopRecording();
            return;
        }

        if (ArmedTrack is null)
        {
            SetArmed(VoiceTrack(), true);
        }

        var countdown = new CancellationTokenSource();
        _countdown = countdown;
        RecordingState = RecordingState.Countdown;
        RecordStatus = string.Empty;
        PausePlayback();
        _recordStart = Playhead;
        _livePeaks = [];
        _countdownLabel = Loc["Live_GetReady"];
        ShowLiveTake(_countdownLabel, recording: false, MediaTime.Zero);
        try
        {
            await _microphone;
            countdown.Token.ThrowIfCancellationRequested();
            if (_recorder is null)
            {
                _microphone = OpenMicrophoneAsync();
                await _microphone;
                countdown.Token.ThrowIfCancellationRequested();
            }

            for (var left = _services.Settings.RecordCountdownSeconds; left > 0; left--)
            {
                RecordStatus = Loc.Format("Record_CountingDown", left);
                ShowLiveTake(RecordStatus, recording: false, MediaTime.Zero);
                await Task.Delay(1000, countdown.Token);
            }

            StartRecording();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            countdown.Dispose();
        }
    }

    /// <summary>The track of earlier takes (or the one armed by hand before), created on the first recording.</summary>
    private Track VoiceTrack()
    {
        if (Tracks.FirstOrDefault(t => t.Id == _document.VoiceTrackId && t.Kind == TrackKind.Audio) is { } existing)
        {
            return existing;
        }

        var track = new Track(TrackKind.Audio, Loc["Doc_VoiceTrack"]);
        Execute(new InsertItemCommand<Track>(Tracks, Tracks.Count, track, "Cmd_AddVoiceTrack"));
        return track;
    }

    public override async Task<PendingSave> PrepareSaveAsync(string projectPath)
    {
        var unsaved = Path.GetFullPath(_services.Paths.RecordingsDirectory) + Path.DirectorySeparatorChar;
        var takes = _document.Media.Concat(_takes).Distinct()
            .Where(m => Path.GetFullPath(m.Path).StartsWith(unsaved, StringComparison.OrdinalIgnoreCase) && m.Exists)
            .ToList();
        if (takes.Count == 0)
        {
            return PendingSave.Nothing;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var stem = Loc.Format("Record_FileStem", Path.GetFileNameWithoutExtension(projectPath));
        var moved = new List<(MediaReference Media, string From, string To)>();
        var pending = new PendingSave(
            () => moved.ForEach(m => TryDelete(m.From)),
            () => moved.ForEach(m =>
            {
                m.Media.Path = m.From;
                TryDelete(m.To);
            }));
        try
        {
            foreach (var media in takes)
            {
                var from = media.Path;
                var to = await Task.Run(() => CopyToFreeName(from, folder, stem));
                media.Path = to;
                moved.Add((media, from, to));
            }
        }
        catch
        {
            pending.Rollback();
            throw;
        }

        return pending;
    }

    private static string CopyToFreeName(string source, string folder, string stem)
    {
        Directory.CreateDirectory(folder);
        for (var number = 1; ; number++)
        {
            var target = Path.Combine(folder, $"{stem} {number:000}.wav");
            if (!File.Exists(target))
            {
                File.Copy(source, target, overwrite: false);
                return target;
            }
        }
    }

    /// <summary>A leftover copy is harmless, so failing to delete one is only logged.</summary>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Deleting {path}", ex);
        }
    }

    private void CancelCountdown(CancellationTokenSource countdown, string status)
    {
        if (_countdown == countdown && RecordingState == RecordingState.Countdown)
        {
            _countdown = null;
            RecordingState = RecordingState.Idle;
            RecordStatus = status;
            LiveTake = null;
        }
    }

    private void StartRecording()
    {
        if (_recorder is not { } recorder || ArmedTrack is null)
        {
            CancelCountdown(_countdown!, string.Empty);
            return;
        }

        var folder = Document.FilePath is { } project
            ? Path.GetDirectoryName(Path.GetFullPath(project))!
            : _services.RecordingsDirectory(Document.Id);
        var name = Document.FilePath is { } saved
            ? Path.GetFileNameWithoutExtension(saved)
            : string.Join('_', Document.Title.Split(Path.GetInvalidFileNameChars()));
        var stem = Loc.Format("Record_FileStem", name);
        var playing = _document.Duration > MediaTime.Zero;
        _recordStart = Playhead;
        try
        {
            Directory.CreateDirectory(folder);
            recorder.Begin(folder, stem, _recordStart, playing ? _audioClock : null, TimeSpan.FromMilliseconds(_services.Settings.RecordLatencyMilliseconds));
        }
        catch (RecordingException ex)
        {
            Log.Error("Starting a recording", ex);
            CancelCountdown(_countdown!, string.Empty);
            ShowRecordingError(ex.Error);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Creating {folder}", ex);
            CancelCountdown(_countdown!, string.Empty);
            ShowRecordingError(RecordingError.WriteFailed);
            return;
        }

        _countdown = null;
        RecordingState = RecordingState.Recording;
        UpdateAudioTimeline();
        if (playing)
        {
            _player.Seek(_recordStart);
            _player.Play(1);
            IsPlaying = true;
        }

        TickRecording();
    }

    /// <summary>Cancels a countdown, or ends the recording and puts the take on the timeline.</summary>
    public void StopRecording()
    {
        if (RecordingState == RecordingState.Countdown)
        {
            var countdown = _countdown!;
            countdown.Cancel();
            CancelCountdown(countdown, string.Empty);
            return;
        }

        if (RecordingState != RecordingState.Recording || _recorder is not { } recorder)
        {
            return;
        }

        var result = recorder.Stop(Rate);
        ReleaseMicrophone();
        LiveTake = null;
        RecordingState = RecordingState.Idle;
        PausePlayback();
        UpdateAudioTimeline();
        AddTake(result);

        if (result.Error != RecordingError.None)
        {
            ShowRecordingError(result.Error);
            Disarm();
        }
        else if (IsArmed || _checkingMicrophone)
        {
            _microphone = OpenMicrophoneAsync();
        }
    }

    private void AddTake(RecordingResult result)
    {
        if (result.Path is null || ArmedTrack is not { } armed)
        {
            RecordStatus = Loc["Record_Nothing"];
            return;
        }

        var properties = new MediaProperties(
            result.Duration, "wav", null, new AudioStreamProperties("pcm_s16le", VoiceRecorder.SampleRate, 1));
        var media = new MediaReference(MediaKind.Audio, result.Path, properties: properties);
        _takes.Add(media);
        var steps = new List<IUndoableCommand> { new InsertItemCommand<MediaReference>(_document.Media, _document.Media.Count, media, "Cmd_Record") };
        if (!Tracks.Contains(armed))
        {
            // Its creation was undone while recording.
            steps.Add(new InsertItemCommand<Track>(Tracks, Tracks.Count, armed, "Cmd_Record"));
        }

        var edit = TimelineEditor.PlaceRecording(_document, media.Id, armed, result.Start, result.Duration);
        steps.Add(new TimelineEditCommand(_document, edit, "Cmd_Record"));
        Execute(new CompositeCommand("Cmd_Record", steps));
        RecordStatus = Loc.Format("Record_Saved", media.Name, armed.Name);
        SeekTo(result.Start + result.Duration);
    }

    private void TickRecording()
    {
        if (_recorder is not { } recorder)
        {
            InputLevel = 0;
            return;
        }

        UpdateMeter(recorder);
        if (RecordingState != RecordingState.Recording)
        {
            return;
        }

        var recorded = recorder.Recorded;
        RecordStatus = Loc.Format("Record_Recording", Rate.Timecode(recorded));
        recorder.CopyPeaks(_livePeaks);
        ShowLiveTake(Loc["Live_Recording"], recording: true, recorded);
        if (!_player.IsPlaying)
        {
            Playhead = Rate.FloorToFrame(_recordStart + recorded);
        }
    }

    private void UpdateMeter(VoiceRecorder recorder)
    {
        var peak = recorder.TakePeak();
        var level = peak <= 0 ? 0 : Math.Clamp(1 - 20 * Math.Log10(peak) / MeterFloorDecibels, 0, 1);
        InputLevel = Math.Max(level, InputLevel * MeterFall);

        // The words between pauses count, not each instant: keep the loudest of the last second and a half.
        var clipped = recorder.TakeInputClipped();
        if (peak >= _heldPeak || clipped || --_heldTicks <= 0)
        {
            (_heldPeak, _heldTicks, _inputClipped) = (peak, MeterHoldTicks, clipped);
        }

        var decibels = 20 * Math.Log10(Math.Max(_heldPeak, 1e-6));
        Level = _inputClipped || decibels >= LoudAboveDecibels ? MicrophoneLevel.TooLoud
            : decibels < SilentBelowDecibels ? MicrophoneLevel.Silent
            : decibels < LowBelowDecibels ? MicrophoneLevel.Low
            : MicrophoneLevel.Good;
    }

    private void DisarmRemovedTrack()
    {
        if (ArmedTrack is not null && !IsRecordingBusy && !Tracks.Contains(ArmedTrack))
        {
            Disarm();
        }
    }

    private void InitializeRecording()
    {
        Tracks.CollectionChanged += (_, _) => DisarmRemovedTrack();
        InputDevices.Add(new Choice<string?>(null, Loc["Record_DefaultDevice"]));
        SelectInputDevice(_services.Settings.AudioInputDevice);
        _services.SettingsChanged += OnSettingsChanged;
        _ = LoadInputDevicesAsync();
    }

    private async Task LoadInputDevicesAsync()
    {
        var devices = await Task.Run(_services.Media.ListInputDevices);
        if (_closed)
        {
            return;
        }

        foreach (var device in devices.Where(d => InputDevices.All(c => c.Value != d)))
        {
            InputDevices.Add(new Choice<string?>(device, DeviceNames.Display(device)));
        }
    }

    private void SelectInputDevice(string? device)
    {
        var choice = InputDevices.FirstOrDefault(c => c.Value == device);
        if (choice is null)
        {
            choice = new Choice<string?>(device, DeviceNames.Display(device!));
            InputDevices.Add(choice);
        }

        SelectedInputDevice = choice;
    }

    partial void OnSelectedInputDeviceChanged(Choice<string?>? oldValue, Choice<string?>? newValue)
    {
        if (oldValue is null || newValue is null || oldValue.Value == newValue.Value)
        {
            return;
        }

        _services.Settings.AudioInputDevice = newValue.Value;
        _services.SaveSettings();
        if (IsMicrophoneOn && !IsRecordingBusy)
        {
            ReleaseMicrophone();
            _microphone = OpenMicrophoneAsync();
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        SelectInputDevice(_services.Settings.AudioInputDevice);
        OnPropertyChanged(nameof(CountdownIndex));
        OnPropertyChanged(nameof(MuteOtherTracks));
        OnPropertyChanged(nameof(LatencyMilliseconds));
        OnPropertyChanged(nameof(InputVolumePercent));
        OnPropertyChanged(nameof(InputVolumeText));

        // The language may have changed.
        _tonePresets = null;
        OnPropertyChanged(nameof(TonePresets));
        OnPropertyChanged(nameof(LevelText));
        RaiseEnhancementProperties();
    }

    private async Task OpenMicrophoneAsync()
    {
        var version = ++_microphoneVersion;
        var device = _services.Settings.AudioInputDevice;
        VoiceRecorder recorder;
        try
        {
            recorder = await Task.Run(() => _services.Media.OpenRecorder(device));
        }
        catch (RecordingException ex)
        {
            Log.Error("Opening the microphone", ex);
            if (version == _microphoneVersion && !_closed)
            {
                StopRecording();
                _checkingMicrophone = false;
                Disarm();
                ShowRecordingError(ex.Error);
            }

            return;
        }

        if (version != _microphoneVersion || _closed)
        {
            recorder.Dispose();
            return;
        }

        recorder.Failed += (_, error) => PostToUi(() => OnRecorderFailed(recorder, error));
        recorder.Gain = _services.Settings.RecordInputGainPercent / 100.0;
        _recorder = recorder;
        if (recorder.Error != RecordingError.None)
        {
            OnRecorderFailed(recorder, recorder.Error);
        }
    }

    private void OnRecorderFailed(VoiceRecorder recorder, RecordingError error)
    {
        if (recorder != _recorder)
        {
            return;
        }

        if (RecordingState == RecordingState.Recording)
        {
            StopRecording();
            return;
        }

        StopRecording();
        _checkingMicrophone = false;
        Disarm();
        ShowRecordingError(error);
    }

    private void ReleaseMicrophone()
    {
        _microphoneVersion++;
        _recorder?.Dispose();
        _recorder = null;
        InputLevel = 0;
        Level = MicrophoneLevel.Silent;
        _heldPeak = 0;
    }

    private void Disarm()
    {
        ArmedTrack = null;
        ReleaseMicrophone();
        ArmingChanged();
    }

    private void ArmingChanged()
    {
        OnPropertyChanged(nameof(ArmedTrack));
        OnPropertyChanged(nameof(IsArmed));
        OnPropertyChanged(nameof(IsMicrophoneOn));
        foreach (var header in TrackHeaders)
        {
            header.RefreshArmed();
        }
    }

    private void ShowRecordingError(RecordingError error)
    {
        var key = error switch
        {
            RecordingError.DeviceUnavailable => "Record_NoMicrophone",
            RecordingError.DeviceLost => "Record_DeviceLost",
            RecordingError.DiskFull => "Record_DiskFull",
            _ => "Record_WriteFailed",
        };
        _ = Dialogs.ShowMessageAsync(Loc["Record_Title"], Loc[key]);
    }

    private void UpdateAudioTimeline()
    {
        MeasureImprovedFiles();
        _audioClock.SetTimeline(AudioTimeline.From(
            _document,
            RecordingState == RecordingState.Recording && MuteOtherTracks ? ArmedTrack?.Id : null,
            path => _profiles.GetValueOrDefault(path),
            HearOriginal ? EnhanceTrack?.Id : null));
        RaiseHints();
    }

    private void CloseRecording()
    {
        _services.SettingsChanged -= OnSettingsChanged;
        StopRecording();
        ReleaseMicrophone();
    }
}
