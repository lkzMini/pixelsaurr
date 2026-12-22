using Pixelsaurr.App.Services;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.App.Tests;

/// <summary>Sound hardware that plays nothing and records what a test feeds it.</summary>
internal sealed class FakeAudio
{
    public FakeAudio() => Platform = new AudioDevicePlatform(
        Open,
        _ => throw new InvalidOperationException("tests have no audio output"),
        () => ["Fake microphone"]);

    public AudioDevicePlatform Platform { get; }

    public bool HasMicrophone { get; set; } = true;

    public List<FakeMicrophone> Opened { get; } = [];

    public FakeMicrophone Microphone => Opened[^1];

    private IAudioInput Open(string? name)
    {
        if (!HasMicrophone)
        {
            throw new InvalidOperationException("no capture device");
        }

        var microphone = new FakeMicrophone(name);
        Opened.Add(microphone);
        return microphone;
    }
}

internal sealed class FakeMicrophone(string? name) : IAudioInput
{
    private readonly Lock _gate = new();
    private long _pending;

    public string? Name => name;

    public bool Connected { get; set; } = true;

    public bool Disposed { get; private set; }

    public bool IsConnected => Connected;

    public int AvailableFrames
    {
        get
        {
            lock (_gate)
            {
                return (int)_pending;
            }
        }
    }

    public void Capture(int frames)
    {
        lock (_gate)
        {
            _pending += frames;
        }
    }

    public void StartCapture()
    {
    }

    public int Read(Span<short> destination)
    {
        lock (_gate)
        {
            var count = (int)Math.Min(_pending, destination.Length);
            destination[..count].Fill(8000);
            _pending -= count;
            return count;
        }
    }

    public void StopCapture()
    {
    }

    public void Dispose() => Disposed = true;
}
