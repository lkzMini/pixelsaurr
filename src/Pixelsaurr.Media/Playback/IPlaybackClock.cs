using System.Diagnostics;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Playback;

/// <summary>
/// The time source of playback. The preview follows whatever this says, so phase 5 can make the audio device the master
/// clock without touching the player.
/// </summary>
public interface IPlaybackClock
{
    /// <summary>Current timeline position; frozen while stopped.</summary>
    MediaTime Position { get; }

    bool IsRunning { get; }

    /// <summary>Playback rate while running: 1 = normal, 2 = double, -1 = backwards.</summary>
    int Speed { get; }

    /// <summary>Starts running from <paramref name="from"/>.</summary>
    void Start(MediaTime from, int speed = 1);

    /// <summary>Freezes at the current position.</summary>
    void Pause();

    /// <summary>Moves the clock (running or not) without changing whether it runs.</summary>
    void Seek(MediaTime position);
}

/// <summary>Clock driven by the system's monotonic timer.</summary>
public sealed class SystemPlaybackClock : IPlaybackClock
{
    private readonly Lock _gate = new();
    private MediaTime _anchor;
    private long _anchorStamp;
    private int _speed = 1;
    private bool _running;

    public MediaTime Position
    {
        get
        {
            lock (_gate)
            {
                return _running ? _anchor + Elapsed() : _anchor;
            }
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    public int Speed
    {
        get
        {
            lock (_gate)
            {
                return _speed;
            }
        }
    }

    public void Start(MediaTime from, int speed = 1)
    {
        lock (_gate)
        {
            _anchor = from;
            _anchorStamp = Stopwatch.GetTimestamp();
            _speed = speed == 0 ? 1 : speed;
            _running = true;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_running)
            {
                _anchor += Elapsed();
                _running = false;
            }
        }
    }

    public void Seek(MediaTime position)
    {
        lock (_gate)
        {
            _anchor = position;
            _anchorStamp = Stopwatch.GetTimestamp();
        }
    }

    private MediaTime Elapsed()
    {
        var elapsed = Stopwatch.GetTimestamp() - _anchorStamp;
        return new MediaTime((long)((Int128)elapsed * MediaTime.TicksPerSecond * _speed / Stopwatch.Frequency));
    }
}
