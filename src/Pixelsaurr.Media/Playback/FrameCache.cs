namespace Pixelsaurr.Media.Playback;

/// <summary>Identifies a decoded preview frame: the file, the source time that was asked for, and the output size.</summary>
public readonly record struct FrameKey(string Path, long SourceTicks, int Width, int Height);

/// <summary>Least-recently-used cache of decoded frames, bounded by memory.</summary>
public sealed class FrameCache(long maxBytes)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<FrameKey, LinkedListNode<(FrameKey Key, VideoFrame Frame)>> _index = [];
    private readonly LinkedList<(FrameKey Key, VideoFrame Frame)> _order = new();
    private long _bytes;

    public long Bytes
    {
        get
        {
            lock (_gate)
            {
                return _bytes;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _index.Count;
            }
        }
    }

    public bool TryGet(FrameKey key, out VideoFrame frame)
    {
        lock (_gate)
        {
            if (_index.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                frame = node.Value.Frame;
                return true;
            }
        }

        frame = null!;
        return false;
    }

    public void Add(FrameKey key, VideoFrame frame)
    {
        if (frame.ByteCount > maxBytes)
        {
            return;
        }

        lock (_gate)
        {
            if (_index.Remove(key, out var existing))
            {
                _order.Remove(existing);
                _bytes -= existing.Value.Frame.ByteCount;
            }

            _index[key] = _order.AddFirst((key, frame));
            _bytes += frame.ByteCount;
            while (_bytes > maxBytes && _order.Last is { } oldest)
            {
                _order.RemoveLast();
                _index.Remove(oldest.Value.Key);
                _bytes -= oldest.Value.Frame.ByteCount;
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _index.Clear();
            _order.Clear();
            _bytes = 0;
        }
    }
}
