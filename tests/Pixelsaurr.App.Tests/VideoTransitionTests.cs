using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Tests;

public sealed partial class VideoDocumentViewModelTests
{
    /// <summary>A project with two 2-second stills, one after the other.</summary>
    private VideoDocumentViewModel WithACut()
    {
        var viewModel = NewProject();
        var media = new MediaReference(MediaKind.Image, Path.Combine(_root, "photo.png"));
        viewModel.Project.Media.Add(media);
        var length = MediaTime.FromSeconds(2);
        viewModel.Project.Tracks[0].Clips =
        [
            new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.Zero, length),
            new Clip(Guid.NewGuid(), media.Id, length, MediaTime.Zero, length),
        ];
        viewModel.Project.RaiseTimelineChanged();
        return viewModel;
    }

    [Fact]
    public void A_transition_button_adds_to_the_nearest_cut_and_the_panel_edits_it()
    {
        var viewModel = WithACut();
        viewModel.SeekTo(MediaTime.FromSeconds(1.8));

        viewModel.AddTransitionCommand.Execute(TransitionKind.CrossDissolve);

        Assert.True(viewModel.ShowsTransitionProperties);
        Assert.False(viewModel.ShowsClipProperties);
        Assert.Equal(TransitionKind.CrossDissolve, viewModel.SelectedTransitionKind!.Value);
        Assert.Equal(0.52m, viewModel.TransitionSeconds);
        Assert.Empty(viewModel.TransitionNote);

        viewModel.TransitionSeconds = 30;
        Assert.Equal(4m, viewModel.TransitionSeconds);
        Assert.NotEmpty(viewModel.TransitionNote);

        viewModel.SelectedTransitionKind = viewModel.TransitionKinds.First(k => k.Value == TransitionKind.FadeWhite);
        Assert.Equal(TransitionKind.FadeWhite, viewModel.Project.Tracks[0].Clips[1].TransitionIn!.Kind);

        viewModel.DeleteSelectedCommand.Execute(null);
        Assert.Null(viewModel.Project.Tracks[0].Clips[1].TransitionIn);
        Assert.Equal(2, viewModel.Project.Tracks[0].Clips.Length);
        Assert.False(viewModel.ShowsTransitionProperties);

        viewModel.Document.History.Undo();
        Assert.NotNull(viewModel.Project.Tracks[0].Clips[1].TransitionIn);
    }

    [Fact]
    public void A_dissolve_where_no_clips_touch_is_explained_instead_of_added()
    {
        var viewModel = NewProject();

        viewModel.AddTransitionCommand.Execute(TransitionKind.CrossDissolve);

        Assert.NotEmpty(viewModel.TimelineNotice);
        Assert.Equal(viewModel.TimelineNotice, viewModel.NextStep);
        Assert.False(viewModel.ShowsTransitionProperties);
    }
}
