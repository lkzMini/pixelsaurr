using System.Runtime.InteropServices;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Playback;
using Silk.NET.OpenAL;

namespace Pixelsaurr.Media.Tests;

public partial class OpenALTests
{
    [Fact]
    public unsafe void Default_playback_device_opens()
    {
        RequireSilentOutputOnWindows();
        using var alc = ALContext.GetApi(soft: OperatingSystem.IsWindows());

        var device = alc.OpenDevice(null);
        try
        {
            Assert.True(device != null, "OpenAL could not open the default output device.");
        }
        finally
        {
            if (device != null)
            {
                alc.CloseDevice(device);
            }
        }
    }

    [Fact]
    public void Lists_output_and_input_devices()
    {
        var outputs = AudioDevices.ListOutputDevices();
        var inputs = AudioDevices.ListInputDevices();

        Assert.True(AudioDevices.IsAvailable);
        Assert.NotEmpty(outputs.Devices);
        Assert.Equal(SystemHasMicrophone(), inputs.Devices.Count > 0);
        Assert.Contains(outputs.DefaultDevice, outputs.Devices);
    }

    [Fact]
    public void Output_plays_silent_buffers_stops_and_can_queue_again()
    {
        RequireSilentOutputOnWindows();
        using var output = OpenAlAudioOutput.Open(null, AudioPlaybackClock.BufferFrames, AudioPlaybackClock.BufferCount);
        var silence = new float[AudioPlaybackClock.BufferFrames * AudioFormat.Channels];
        for (var i = 0; i < AudioPlaybackClock.BufferCount; i++)
        {
            output.Queue(silence);
        }

        output.Play();

        var deadline = Environment.TickCount64 + 2000;
        while (output.SampleOffset == 0 && output.ProcessedBuffers == 0 && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(5);
        }

        Assert.True(output.SampleOffset > 0 || output.ProcessedBuffers > 0, "the source did not advance");
        output.StopAndClear();
        for (var i = 0; i < AudioPlaybackClock.BufferCount; i++)
        {
            output.Queue(silence);
        }

        output.Play();
        Assert.True(output.IsPlaying);
        output.StopAndClear();
    }

    [Fact]
    public void Closing_one_output_does_not_disturb_another()
    {
        RequireSilentOutputOnWindows();
        using var first = OpenAlAudioOutput.Open(null, AudioPlaybackClock.BufferFrames, AudioPlaybackClock.BufferCount);
        using (var second = OpenAlAudioOutput.Open(null, AudioPlaybackClock.BufferFrames, AudioPlaybackClock.BufferCount))
        {
            second.Queue(new float[AudioPlaybackClock.BufferFrames * AudioFormat.Channels]);
        }

        for (var i = 0; i < AudioPlaybackClock.BufferCount; i++)
        {
            first.Queue(new float[AudioPlaybackClock.BufferFrames * AudioFormat.Channels]);
        }

        first.Play();

        Assert.True(first.IsConnected);
        Assert.True(first.IsPlaying);
    }

    /// <summary>A Windows without microphones is a normal one (the computers of GitHub Actions), and the list has to agree with it.</summary>
    private static bool SystemHasMicrophone() => !OperatingSystem.IsWindows() || WaveInGetNumDevs() > 0;

    [LibraryImport("winmm.dll", EntryPoint = "waveInGetNumDevs")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint WaveInGetNumDevs();

    /// <summary>
    /// Fails before any device is opened if alsoft.ini (or ALSOFT_DRIVERS) did not select the silent backend.
    /// Linux uses the system's default output, as it always has.
    /// </summary>
    private static void RequireSilentOutputOnWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains("No Output", AudioDevices.ListOutputDevices().DefaultDevice, StringComparison.Ordinal);
        }
    }
}
