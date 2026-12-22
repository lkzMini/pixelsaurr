using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.App.Tests;

public sealed partial class VideoDocumentViewModelTests
{
    [Fact]
    public void The_guide_shows_until_closed_and_can_be_reopened_from_help()
    {
        var guide = _main.Guide;
        Assert.True(guide.IsVisible);
        Assert.False(guide.BackCommand.CanExecute(null));

        guide.NextCommand.Execute(null);
        guide.CloseCommand.Execute(null);

        Assert.False(guide.IsVisible);
        Assert.False(new GuideViewModel(_services).IsVisible);

        _main.ShowGuideCommand.Execute(null);
        Assert.True(guide.IsVisible);
        Assert.Equal(0, guide.Index);
        while (!guide.IsLast)
        {
            guide.NextCommand.Execute(null);
        }

        guide.NextCommand.Execute(null);
        Assert.False(guide.IsVisible);
    }
}
