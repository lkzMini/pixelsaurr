using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.Media.Tests;

internal sealed class FakeStills(Func<string, VideoFrame> frameOf) : IStillImageLoader
{
    public FakeStills(VideoFrame frame)
        : this(_ => frame)
    {
    }

    public StillImage Load(string path, int maxWidth, int maxHeight) => new(frameOf(path), 4000, 3000);
}
