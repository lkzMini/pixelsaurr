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

/// <summary>
/// Voice-over recording (docs/DECISIONS.md D-031). Arming an audio track opens the microphone, so its level can be checked;
/// recording plays the timeline from the playhead and adds the take as one undoable clip when it stops.
/// </summary>
public sealed partial class VideoDocumentViewModel
{
    private const double MeterFloorDecibels = -60;
    private const double MeterFall = 0.85;

    private static readonly int[] Countdowns = [0, 3, 5];

    private VoiceRecorder? _recorder;
    private Task _microphone = Task.CompletedTask;
    private int _microphoneVersion;
    private CancellationTokenSource? _countdown;
    private MediaTime _recordStart;

    /// <summary>Set by the shell: saves the project, asking for a name if needed; false if it was not saved.</summary>
    public Func<Task<bool>>? SaveProject { get; set; }

    public Track? ArmedTrack { get; private set; }

    public bool IsArmed => ArmedTrack is not null;

    /// <summary>Completes when the microphone of the armed track is open (or could not be opened).</summary>
    public Task MicrophoneReady => _microphone;

    public ObservableCollection<Choice<string?>> InputDevices { get; } = [];

    public IReadOnlyList<string> CountdownNames { get; } = [.. Countdowns.Select(s => $"{s} s")];

    [ObservableProperty]
    public partial Choice<string?>? SelectedInputDevice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRecordingBusy), nameof(RecordButtonText))]
    public partial RecordingState RecordingState { get; set; }

    [ObservableProperty]
    public partial string RecordStatus { get; set; } = string.Empty;

    /// <summary>Level of the microphone on a decibel scale, 0 to 1.</summary>
    [ObservableProperty]
    public partial double InputLevel { get; set; }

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
            RecordStatus = Loc["Record_ArmFirst"];
            return;
        }

        var countdown = new CancellationTokenSource();
        _countdown = countdown;
        RecordingState = RecordingState.Countdown;
        RecordStatus = string.Empty;
        PausePlayback();
        try
        {
            if (Document.FilePath is null && (SaveProject is null || !await SaveProject()))
            {
                CancelCountdown(countdown, Loc["Record_SaveFirst"]);
                return;
            }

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

    private void CancelCountdown(CancellationTokenSource countdown, string status)
    {
        if (_countdown == countdown && RecordingState == RecordingState.Countdown)
        {
            _countdown = null;
            RecordingState = RecordingState.Idle;
            RecordStatus = status;
        }
    }

    private void StartRecording()
    {
        if (_recorder is not { } recorder || ArmedTrack is null || Document.FilePath is not { } project)
        {
            CancelCountdown(_countdown!, string.Empty);
            return;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(project))!;
        var stem = Loc.Format("Record_FileStem", Path.GetFileNameWithoutExtension(project));
        var playing = _document.Duration > MediaTime.Zero;
        _recordStart = Playhead;
        try
        {
            recorder.Begin(folder, stem, _recordStart, playing ? _audioClock : null, TimeSpan.FromMilliseconds(_services.Settings.RecordLatencyMilliseconds));
        }
        catch (RecordingException ex)
        {
            Log.Error("Starting a recording", ex);
            CancelCountdown(_countdown!, string.Empty);
            ShowRecordingError(ex.Error);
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
        RecordingState = RecordingState.Idle;
        PausePlayback();
        UpdateAudioTimeline();
        AddTake(result);

        if (result.Error != RecordingError.None)
        {
            ShowRecordingError(result.Error);
            Disarm();
        }
        else if (IsArmed)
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
        var name = Loc.Format("Doc_AudioTrackN", Tracks.Count(t => t.Kind == TrackKind.Audio) + 1);
        var (edit, newTrack) = TimelineEditor.PlaceRecording(_document, media.Id, armed, result.Start, result.Duration, name);
        var steps = new List<IUndoableCommand> { new InsertItemCommand<MediaReference>(_document.Media, _document.Media.Count, media, "Cmd_Record") };
        if (newTrack is not null)
        {
            steps.Add(new InsertItemCommand<Track>(Tracks, Tracks.Count, newTrack, "Cmd_Record"));
        }

        steps.Add(new TimelineEditCommand(_document, edit, "Cmd_Record"));
        Execute(new CompositeCommand("Cmd_Record", steps));
        RecordStatus = Loc.Format("Record_Saved", media.Name, edit.Changes[0].Track.Name);
        SeekTo(result.Start + result.Duration);
    }

    private void TickRecording()
    {
        if (_recorder is not { } recorder)
        {
            InputLevel = 0;
            return;
        }

        var peak = recorder.TakePeak();
        var level = peak <= 0 ? 0 : Math.Clamp(1 - 20 * Math.Log10(peak) / MeterFloorDecibels, 0, 1);
        InputLevel = Math.Max(level, InputLevel * MeterFall);
        if (RecordingState != RecordingState.Recording)
        {
            return;
        }

        var recorded = recorder.Recorded;
        RecordStatus = Loc.Format("Record_Recording", Rate.Timecode(recorded));
        if (!_player.IsPlaying)
        {
            Playhead = Rate.FloorToFrame(_recordStart + recorded);
        }
    }

    private void InitializeRecording()
    {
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
            InputDevices.Add(new Choice<string?>(device, device));
        }
    }

    private void SelectInputDevice(string? device)
    {
        var choice = InputDevices.FirstOrDefault(c => c.Value == device);
        if (choice is null)
        {
            choice = new Choice<string?>(device, device!);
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
        if (IsArmed && !IsRecordingBusy)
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
        Disarm();
        ShowRecordingError(error);
    }

    private void ReleaseMicrophone()
    {
        _microphoneVersion++;
        _recorder?.Dispose();
        _recorder = null;
        InputLevel = 0;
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

    private void UpdateAudioTimeline() =>
        _audioClock.SetTimeline(AudioTimeline.From(
            _document, RecordingState == RecordingState.Recording && MuteOtherTracks ? ArmedTrack?.Id : null));

    private void CloseRecording()
    {
        _services.SettingsChanged -= OnSettingsChanged;
        StopRecording();
        ReleaseMicrophone();
    }
}
