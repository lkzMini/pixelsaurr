namespace Pixelsaurr.App.ViewModels;

/// <summary>What the meter says about the microphone over the last moment.</summary>
public enum MicrophoneLevel
{
    Silent,
    Low,
    Good,
    TooLoud,
}

/// <summary>
/// Turns the peaks read on every tick into a verdict that holds still while somebody talks: the loudest peak of the last
/// second and a half counts, so neither a pause between words nor a tick without new samples reads as silence.
/// </summary>
public sealed class MicrophoneMeter
{
    /// <summary>Ticks remembered (the meter is read 30 times per second).</summary>
    public const int WindowTicks = 45;

    private const double FloorDecibels = -60;
    private const double Fall = 0.85;
    private const double SilentBelowDecibels = -50;
    private const double LowBelowDecibels = -30;
    private const double LoudAboveDecibels = -1;

    private readonly (double Peak, bool Clipped)[] _window = new (double, bool)[WindowTicks];
    private int _next;

    /// <summary>Height of the bar on a decibel scale, 0 to 1: it jumps up at once and falls gradually.</summary>
    public double Bar { get; private set; }

    public MicrophoneLevel Level { get; private set; }

    /// <summary>The input itself was cut within the window, whatever volume the app applies to it.</summary>
    public bool Clipped { get; private set; }

    public void Add(double peak, bool clipped)
    {
        _window[_next] = (peak, clipped);
        _next = (_next + 1) % WindowTicks;
        Bar = Math.Max(Math.Clamp(1 - (Decibels(peak) / FloorDecibels), 0, 1), Bar * Fall);

        Clipped = _window.Any(w => w.Clipped);
        var loudest = Decibels(_window.Max(w => w.Peak));
        Level = Clipped || loudest >= LoudAboveDecibels ? MicrophoneLevel.TooLoud
            : loudest < SilentBelowDecibels ? MicrophoneLevel.Silent
            : loudest < LowBelowDecibels ? MicrophoneLevel.Low
            : MicrophoneLevel.Good;
    }

    public void Reset()
    {
        Array.Clear(_window);
        (Bar, Level, Clipped) = (0, MicrophoneLevel.Silent, false);
    }

    private static double Decibels(double peak) => 20 * Math.Log10(Math.Max(peak, 1e-6));
}
