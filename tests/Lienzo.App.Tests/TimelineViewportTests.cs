using Lienzo.App.ViewModels;

namespace Lienzo.App.Tests;

public class TimelineViewportTests
{
    [Fact]
    public void Vertical_scroll_stays_within_the_tracks()
    {
        var viewport = new TimelineViewport();
        var changes = 0;
        viewport.Changed += (_, _) => changes++;
        viewport.SetVerticalExtent(500, 200);
        viewport.SetVerticalExtent(500, 200);
        Assert.Equal((300, 1), (viewport.MaxVerticalOffset, changes));

        viewport.ScrollVerticallyTo(1000);
        Assert.Equal(300, viewport.VerticalOffset);
        viewport.ScrollVerticallyTo(-5);
        Assert.Equal(0, viewport.VerticalOffset);

        viewport.ScrollVerticallyTo(250);
        viewport.SetVerticalExtent(260, 200);
        Assert.Equal(60, viewport.VerticalOffset);
        viewport.SetVerticalExtent(150, 200);
        Assert.Equal(0, viewport.VerticalOffset);
    }
}
