using Avalonia.Media;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Tests;

public sealed partial class VideoDocumentViewModelTests
{
    private VideoDocumentViewModel WithAPhotoAtZero()
    {
        var viewModel = NewProject();
        var photo = new MediaReference(MediaKind.Image, _photo);
        viewModel.Project.Media.Add(photo);
        viewModel.Project.Tracks[0].Clips = [new Clip(Guid.NewGuid(), photo.Id, MediaTime.Zero, MediaTime.Zero, MediaTime.FromSeconds(2))];
        viewModel.Project.RaiseTimelineChanged();
        return viewModel;
    }

    [Fact]
    public void Adding_a_title_at_the_playhead_uses_a_free_video_track_and_can_be_undone()
    {
        var viewModel = WithAPhotoAtZero();
        viewModel.SeekTo(MediaTime.FromSeconds(1));

        viewModel.AddTitleCommand.Execute(null);

        Assert.Equal(3, viewModel.Project.Tracks.Count);
        Assert.Single(viewModel.Project.Tracks[0].Clips);
        var clip = Assert.Single(viewModel.Project.Tracks[1].Clips);
        Assert.Equal((TrackKind.Video, TrackKind.Audio), (viewModel.Project.Tracks[1].Kind, viewModel.Project.Tracks[2].Kind));
        Assert.Equal(MediaTime.FromSeconds(1), clip.Start);
        Assert.Equal(MediaTime.FromSeconds(5), clip.Duration);
        Assert.Equal(Localizer.Instance["Title_DefaultText"], clip.Title!.Text);
        Assert.Equal(clip.Id, Assert.Single(viewModel.SelectedClips));
        Assert.True(viewModel.ShowsTitleProperties);
        Assert.False(viewModel.ShowsClipProperties);
        Assert.False(viewModel.ShowsSoundPanels);
        Assert.False(viewModel.ShowsNoProperties);
        Assert.Equal(Localizer.Instance["Next_Title"], viewModel.NextStep);
        Assert.Equal(MediaKind.Image, Assert.Single(viewModel.Library).Media.Kind);
        Assert.Contains(viewModel.Project.Media, m => m.Kind == MediaKind.Title);

        viewModel.Document.History.Undo();
        Assert.Equal(2, viewModel.Project.Tracks.Count);
        Assert.Empty(viewModel.Project.Tracks[1].Clips);
        Assert.DoesNotContain(viewModel.Project.Media, m => m.Kind == MediaKind.Title);
        Assert.False(viewModel.ShowsTitleProperties);
        Assert.True(viewModel.ShowsNoProperties);

        viewModel.Document.History.Redo();
        Assert.Single(viewModel.Project.Tracks[1].Clips);
        Assert.Contains(viewModel.Project.Media, m => m.Kind == MediaKind.Title);
        Assert.Equal(MediaKind.Image, Assert.Single(viewModel.Library).Media.Kind);
    }

    [Fact]
    public void A_second_title_at_the_same_time_goes_on_a_new_track_above()
    {
        var viewModel = NewProject();

        viewModel.AddTitleCommand.Execute(null);
        viewModel.AddTitleCommand.Execute(null);

        Assert.Equal(4, viewModel.Project.Tracks.Count);
        Assert.Empty(viewModel.Project.Tracks[0].Clips);
        Assert.Single(viewModel.Project.Tracks[1].Clips);
        Assert.Single(viewModel.Project.Tracks[2].Clips);
        Assert.Equal("Video 3", viewModel.Project.Tracks[2].Name);

        viewModel.Document.History.Undo();
        Assert.Equal(3, viewModel.Project.Tracks.Count);
    }

    [Fact]
    public void A_title_added_before_the_video_does_not_push_it_back()
    {
        var viewModel = NewProject();
        viewModel.AddTitleCommand.Execute(null);
        var photo = new MediaReference(MediaKind.Image, _photo);
        viewModel.Project.Media.Add(photo);

        var edit = TimelineEditor.AddMedia(viewModel.Project, photo);
        new TimelineEditCommand(viewModel.Project, edit, "add").Execute();

        Assert.Equal(MediaTime.Zero, Assert.Single(viewModel.Project.Tracks[0].Clips).Start);
    }

    [Fact]
    public void Editing_a_title_changes_the_clip_and_is_undoable()
    {
        var viewModel = NewProject();
        viewModel.AddTitleCommand.Execute(null);
        var clipId = Assert.Single(viewModel.SelectedClips);
        var otherFont = viewModel.Fonts.FirstOrDefault(f => !string.Equals(f, viewModel.TitleFont, StringComparison.OrdinalIgnoreCase));

        viewModel.TitleText = "Hello\nMini";
        if (otherFont is not null)
        {
            viewModel.TitleFont = otherFont;
        }

        viewModel.TitleFontSize = 96;
        viewModel.TitleColor = Color.FromRgb(255, 0, 0);
        viewModel.TitleShadow = true;
        viewModel.TitleShadowColor = Color.FromRgb(10, 20, 30);
        viewModel.TitleBorder = true;
        viewModel.TitleBorderColor = Color.FromRgb(0, 255, 0);
        viewModel.TitleBorderWidth = 5;
        viewModel.TitleXPercent = 25;
        viewModel.TitleYPercent = 80;
        viewModel.TitleFadeInSeconds = 0.5m;
        viewModel.TitleFadeOutSeconds = 1.25m;

        var clip = Assert.Single(viewModel.Project.Tracks[1].Clips, c => c.Id == clipId);
        var title = clip.Title!;
        Assert.Equal("Hello\nMini", title.Text);
        if (otherFont is not null)
        {
            Assert.Equal(otherFont, title.FontFamily);
        }

        Assert.Equal(96, title.FontSize);
        Assert.Equal(VectorDocumentViewModel.ToRgba(Color.FromRgb(255, 0, 0)), title.Color);
        Assert.True(title.Shadow);
        Assert.Equal(VectorDocumentViewModel.ToRgba(Color.FromRgb(10, 20, 30)), title.ShadowColor);
        Assert.True(title.Border);
        Assert.Equal(VectorDocumentViewModel.ToRgba(Color.FromRgb(0, 255, 0)), title.BorderColor);
        Assert.Equal(5, title.BorderWidth);
        Assert.Equal(0.25, title.X);
        Assert.Equal(0.8, title.Y);
        Assert.Equal("25 %", viewModel.TitleXText);
        Assert.Equal("80 %", viewModel.TitleYText);
        Assert.Equal(MediaTime.FromSeconds(0.5), clip.FadeIn);
        Assert.Equal(MediaTime.FromSeconds(1.25), clip.FadeOut);
        Assert.Equal("Hello\nMini", viewModel.TitleText);
        Assert.Equal(96, viewModel.TitleFontSize);
        Assert.Equal(0.5m, viewModel.TitleFadeInSeconds);
        Assert.Equal(1.25m, viewModel.TitleFadeOutSeconds);

        viewModel.Document.History.Undo();
        clip = Assert.Single(viewModel.Project.Tracks[1].Clips, c => c.Id == clipId);
        Assert.Equal(MediaTime.Zero, clip.FadeOut);
        Assert.Equal(0m, viewModel.TitleFadeOutSeconds);

        viewModel.TitleFadeOutSeconds = 2m;
        viewModel.TitleFadeOutSeconds = 3m;
        Assert.Equal(MediaTime.FromSeconds(3), viewModel.Project.Tracks[1].Clips[0].FadeOut);
        viewModel.Document.History.Undo();
        Assert.Equal(MediaTime.Zero, viewModel.Project.Tracks[1].Clips[0].FadeOut);
    }

    [Fact]
    public void Selecting_the_title_shows_its_panel_and_selecting_a_clip_shows_the_clip_panel()
    {
        var viewModel = WithAPhotoAtZero();
        viewModel.AddTitleCommand.Execute(null);
        var titleId = Assert.Single(viewModel.SelectedClips);
        var photoId = viewModel.Project.Tracks[0].Clips[0].Id;

        viewModel.SelectClip(photoId, additive: false);
        Assert.True(viewModel.ShowsClipProperties);
        Assert.False(viewModel.ShowsTitleProperties);
        Assert.Equal(Localizer.Instance["Next_Clip"], viewModel.NextStep);

        viewModel.SelectClip(titleId, additive: false);
        Assert.True(viewModel.ShowsTitleProperties);
        Assert.False(viewModel.ShowsClipProperties);
        Assert.Equal(Localizer.Instance["Next_Title"], viewModel.NextStep);

        viewModel.ClearSelection();
        Assert.False(viewModel.ShowsTitleProperties);
        Assert.True(viewModel.ShowsNoProperties);
    }

    [Fact]
    public async Task A_title_with_its_look_survives_save_and_reopen_outside_the_library()
    {
        var viewModel = NewProject();
        viewModel.AddTitleCommand.Execute(null);
        viewModel.TitleText = "Hello\nWorld";
        viewModel.TitleFontSize = 84;
        viewModel.TitleShadow = true;
        viewModel.TitleBorder = true;
        viewModel.TitleBorderWidth = 4;
        viewModel.TitleXPercent = 30;
        viewModel.TitleYPercent = 70;
        viewModel.TitleFadeInSeconds = 0.4m;
        viewModel.TitleFadeOutSeconds = 0.8m;
        var before = Assert.Single(viewModel.Project.Tracks[1].Clips);
        var title = before.Title!;

        Assert.True(await _main.SaveDocumentAsync(viewModel, saveAs: false));
        _main.CloseTabCommand.Execute(null);
        await _main.OpenPathAsync(ProjectPath);

        var reopened = Assert.IsType<VideoDocumentViewModel>(_main.ActiveDocument);
        var media = Assert.Single(reopened.Project.Media);
        Assert.Equal(MediaKind.Title, media.Kind);
        Assert.True(media.Exists);
        Assert.Empty(reopened.Library);
        var clip = Assert.Single(reopened.Project.Tracks[1].Clips);
        Assert.Equal(before.Id, clip.Id);
        Assert.Equal(title, clip.Title);
        Assert.Equal(MediaTime.FromSeconds(0.4), clip.FadeIn);
        Assert.Equal(MediaTime.FromSeconds(0.8), clip.FadeOut);
        Assert.Empty(_dialogs.Messages);
    }
}
