using Lienzo.Media.Audio;
using Lienzo.Media.Playback;

namespace Lienzo.App.Services;

/// <summary>The sound hardware as the video editor sees it; tests replace it so that nothing is played or recorded.</summary>
public sealed record AudioDevicePlatform(
    Func<string?, IAudioInput> OpenInput,
    Func<string?, IAudioOutput> OpenOutput,
    Func<IReadOnlyList<string>> ListInputs)
{
    public static AudioDevicePlatform Default { get; } = new(
        OpenAlAudioInput.Open,
        name => OpenAlAudioOutput.Open(name, AudioPlaybackClock.BufferFrames, AudioPlaybackClock.BufferCount),
        () => AudioDevices.ListInputDevices().Devices);
}
