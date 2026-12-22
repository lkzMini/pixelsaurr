using System.Runtime.InteropServices;

namespace Pixelsaurr.Media.Playback;

/// <summary>
/// Windows rounds every wait up to its 15.6 ms timer tick, which is about a whole frame at 60 fps. While requested, the
/// process asks for 1 ms ticks, also for the audio thread. Does nothing on other systems.
/// </summary>
internal sealed partial class TimerResolution : IDisposable
{
    private const uint Milliseconds = 1;
    private bool _requested;

    public void Request(bool fine)
    {
        if (fine == _requested || !OperatingSystem.IsWindows())
        {
            return;
        }

        _requested = fine;
        _ = fine ? TimeBeginPeriod(Milliseconds) : TimeEndPeriod(Milliseconds);
    }

    public void Dispose() => Request(false);

    [LibraryImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static partial uint TimeBeginPeriod(uint milliseconds);

    [LibraryImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static partial uint TimeEndPeriod(uint milliseconds);
}
