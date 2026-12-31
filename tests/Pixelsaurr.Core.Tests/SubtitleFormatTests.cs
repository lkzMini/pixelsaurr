using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Core.Tests;

public sealed class SubtitleFormatTests
{
    [Fact]
    public void A_summary_keeps_the_subtitles_row_as_such()
    {
        var document = VideoDocument.CreateBlank("t", VideoSettings.Default, "V", "A");
        document.Tracks.Add(new Track(TrackKind.Video, "S") { IsSubtitles = true });

        var summary = VideoSummary.Create(document, [], [], "s");

        Assert.True(summary.Tracks[^1].IsSubtitles);
    }
}
