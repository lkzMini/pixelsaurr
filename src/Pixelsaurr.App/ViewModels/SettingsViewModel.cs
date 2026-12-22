using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Settings;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.FFmpeg;

namespace Pixelsaurr.App.ViewModels;

public sealed record Choice<T>(T Value, string Label);

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        var settings = services.Settings;
        Language = Languages.First(l => l.Value == settings.Language);
        Theme = Themes.First(t => t.Value == settings.Theme);
        FfmpegPath = settings.FfmpegPath;
        CacheDirectory = settings.CacheDirectory;
        UndoMaxSteps = settings.UndoMaxSteps;
        UndoMaxMemoryMegabytes = settings.UndoMaxMemoryMegabytes;
        AutosaveIntervalSeconds = settings.AutosaveIntervalSeconds;
        OutputDevices.Add(DefaultDevice);
        InputDevices.Add(DefaultDevice);
        AudioOutputDevice = DefaultDevice;
        AudioInputDevice = DefaultDevice;
        _pendingOutput = settings.AudioOutputDevice;
        _pendingInput = settings.AudioInputDevice;
    }

    private readonly string? _pendingOutput;
    private readonly string? _pendingInput;

    public event EventHandler? CloseRequested;

    public IReadOnlyList<Choice<string>> Languages { get; } = [new("en", "English"), new("es", "Español")];

    public IReadOnlyList<Choice<AppTheme>> Themes { get; } =
    [
        new(AppTheme.Dark, Localizer.Instance["Theme_Dark"]),
        new(AppTheme.Light, Localizer.Instance["Theme_Light"]),
    ];

    public ObservableCollection<Choice<string?>> OutputDevices { get; } = [];

    public ObservableCollection<Choice<string?>> InputDevices { get; } = [];

    public string RenderBackend { get; } = RenderInfo.Current?.ToString() ?? Localizer.Instance["Settings_RenderPending"];

    public string CacheHint => Localizer.Instance.Format("Settings_CacheDefault", _services.Paths.CacheDirectory);

    [ObservableProperty]
    public partial Choice<string> Language { get; set; }

    [ObservableProperty]
    public partial Choice<AppTheme> Theme { get; set; }

    [ObservableProperty]
    public partial string? FfmpegPath { get; set; }

    [ObservableProperty]
    public partial string? FfmpegStatus { get; set; }

    [ObservableProperty]
    public partial string? CacheDirectory { get; set; }

    [ObservableProperty]
    public partial Choice<string?> AudioOutputDevice { get; set; }

    [ObservableProperty]
    public partial Choice<string?> AudioInputDevice { get; set; }

    [ObservableProperty]
    public partial string? AudioStatus { get; set; }

    [ObservableProperty]
    public partial decimal UndoMaxSteps { get; set; }

    [ObservableProperty]
    public partial decimal UndoMaxMemoryMegabytes { get; set; }

    [ObservableProperty]
    public partial decimal AutosaveIntervalSeconds { get; set; }

    private static Choice<string?> DefaultDevice => new(null, Localizer.Instance["Settings_AudioDefault"]);

    /// <summary>Lists audio devices in the background. This is the first moment OpenAL gets loaded.</summary>
    public async Task LoadAudioDevicesAsync()
    {
        AudioStatus = Localizer.Instance["Settings_AudioLoading"];
        var (available, outputs, inputs) = await Task.Run(() =>
            (AudioDevices.IsAvailable, AudioDevices.ListOutputDevices(), AudioDevices.ListInputDevices()));

        AudioStatus = available ? null : Localizer.Instance["Settings_AudioUnavailable"];
        AudioOutputDevice = Fill(OutputDevices, outputs.Devices, _pendingOutput);
        AudioInputDevice = Fill(InputDevices, inputs.Devices, _pendingInput);

        static Choice<string?> Fill(ObservableCollection<Choice<string?>> target, IReadOnlyList<string> devices, string? selected)
        {
            foreach (var device in devices)
            {
                target.Add(new Choice<string?>(device, DeviceNames.Display(device)));
            }

            if (selected is not null && target.All(o => o.Value != selected))
            {
                target.Add(new Choice<string?>(selected, DeviceNames.Display(selected)));
            }

            return target.First(o => o.Value == selected);
        }
    }

    [RelayCommand]
    private async Task DetectFfmpeg()
    {
        FfmpegStatus = Localizer.Instance["Settings_Checking"];
        var path = string.IsNullOrWhiteSpace(FfmpegPath) ? await FFmpegExecutable.FindWorkingAsync(null) : FfmpegPath;
        var version = path is null ? null : await FFmpegExecutable.GetVersionAsync(path);
        FfmpegStatus = version is null
            ? Localizer.Instance["Settings_FfmpegNotFound"]
            : Localizer.Instance.Format("Settings_FfmpegFound", $"{path} ({version})");
    }

    [RelayCommand]
    private void Save()
    {
        var settings = _services.Settings.Clone();
        settings.Language = Language.Value;
        settings.Theme = Theme.Value;
        settings.FfmpegPath = FfmpegPath;
        settings.CacheDirectory = CacheDirectory;
        settings.AudioOutputDevice = AudioOutputDevice.Value;
        settings.AudioInputDevice = AudioInputDevice.Value;
        settings.UndoMaxSteps = (int)UndoMaxSteps;
        settings.UndoMaxMemoryMegabytes = (int)UndoMaxMemoryMegabytes;
        settings.AutosaveIntervalSeconds = (int)AutosaveIntervalSeconds;
        _services.UpdateSettings(settings);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
