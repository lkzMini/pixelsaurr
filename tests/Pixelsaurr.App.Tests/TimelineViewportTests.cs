using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Tests;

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

    private static TimelineViewport Project(double seconds, double width = 1000)
    {
        var viewport = new TimelineViewport { ClosestPixelsPerSecond = 25 * TimelineViewport.PixelsPerFrameAtClosest };
        viewport.SetHorizontalExtent(MediaTime.FromSeconds(seconds), width);
        viewport.Fit();
        return viewport;
    }

    [Theory]
    [InlineData(20)]
    [InlineData(7200)]
    public void Fit_shows_the_whole_project_however_long_and_leaves_nothing_to_scroll(double seconds)
    {
        var viewport = Project(seconds);

        Assert.InRange(viewport.ToX(MediaTime.FromSeconds(seconds)), 900, 1000);
        Assert.False(viewport.CanScrollHorizontally);
    }

    [Fact]
    public void Each_step_doubles_or_halves_the_scale_around_the_playhead()
    {
        var viewport = Project(600);
        var fitted = viewport.PixelsPerSecond;
        var playhead = MediaTime.FromSeconds(300);

        viewport.ZoomAround(TimelineViewport.ZoomStep, playhead);

        Assert.Equal(fitted * 2, viewport.PixelsPerSecond, 6);
        Assert.Equal(500, viewport.ToX(playhead), 3);
        Assert.True(viewport.CanScrollHorizontally);
        viewport.ZoomAround(1 / TimelineViewport.ZoomStep, playhead);
        Assert.Equal(fitted, viewport.PixelsPerSecond, 6);
    }

    [Fact]
    public void The_zoom_goes_from_past_the_whole_project_down_to_single_frames()
    {
        var viewport = Project(3600);
        var fitted = viewport.PixelsPerSecond;

        for (var i = 0; i < 40; i++)
        {
            viewport.ZoomAt(2, 200);
        }

        Assert.Equal(48 * 25, viewport.PixelsPerSecond);
        for (var i = 0; i < 40; i++)
        {
            viewport.ZoomAt(0.5, 200);
        }

        Assert.Equal(fitted / 2, viewport.PixelsPerSecond, 6);
    }

    [Fact]
    public void Zooming_at_the_pointer_keeps_what_is_under_it()
    {
        var viewport = Project(600);
        viewport.ZoomAt(8, 0);
        viewport.ScrollTo(MediaTime.FromSeconds(100));
        var under = viewport.ToTime(700);

        viewport.ZoomAt(2, 700);

        Assert.Equal(700, viewport.ToX(under), 3);
    }

    [Fact]
    public void Following_the_playhead_turns_the_page_unless_the_scroll_bar_is_held()
    {
        var viewport = Project(600);
        viewport.ZoomAt(8, 0);
        var past = viewport.ToTime(1200);

        viewport.IsHeld = true;
        viewport.Follow(past);
        Assert.Equal(MediaTime.Zero, viewport.Origin);

        viewport.IsHeld = false;
        viewport.Follow(past);
        Assert.Equal(100, viewport.ToX(past), 3);
        viewport.Follow(MediaTime.Zero);
        Assert.Equal(MediaTime.Zero, viewport.Origin);
    }
}
