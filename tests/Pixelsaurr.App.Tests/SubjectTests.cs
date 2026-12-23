using Avalonia.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.Tests;

/// <summary>What is done with the subject once the model finds it, with a model that always finds the middle of the picture.</summary>
public sealed class SubjectTests : IDisposable
{
    private const int Width = 200;
    private const int Height = 100;

    private readonly FakeDialogs _dialogs = new();
    private readonly RasterDocument _document = RasterDocument.CreateBlank("Test", Width, Height, "Background", (40, 80, 120, 255));
    private readonly RasterDocumentViewModel _viewModel;
    private readonly ICanvasInputHandler _input;
    private readonly FakeFinder _finder = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("pixelsaurr-subject-").FullName;

    public SubjectTests()
    {
        Localizer.Instance.SetLanguage("en");
        _viewModel = new RasterDocumentViewModel(_document, _dir, _dialogs) { SubjectFinder = _finder };
        _input = _viewModel;
        _dialogs.DialogAnswers[typeof(AdjustmentViewModel)] = d => ((AdjustmentViewModel)d).Values;
    }

    public void Dispose()
    {
        _viewModel.Close();
        Directory.Delete(_dir, recursive: true);
    }

    /// <summary>The subject is between 60 and 140.</summary>
    private sealed class FakeFinder : ISubjectFinder
    {
        public int Times { get; private set; }

        public SubjectProblem? Problem { get; set; }

        public bool Waits { get; set; }

        public byte[] Find(PixelBuffer picture, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            Times++;
            progress?.Report(0.5);
            if (Waits)
            {
                cancellationToken.WaitHandle.WaitOne();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return Problem is { } problem
                ? throw new SubjectException(problem)
                : [.. Enumerable.Range(0, picture.Width * picture.Height).Select(i => i % picture.Width is >= 60 and < 140 ? (byte)255 : (byte)0)];
        }
    }

    private (int R, int G, int B) At(int x, int y)
    {
        var (pixels, i) = (_document.Layers[0].Pixels.Pixels, ((y * Width) + x) * 4);
        return (pixels[i + 2], pixels[i + 1], pixels[i]);
    }

    private int Hidden(int layer, int x) => 255 - (_document.Layers[layer].Mask?.Coverage[(50 * Width) + x] ?? 255);

    private (byte Left, byte Middle, byte Right) Marked() => _document.Selection is { } s ? (s.At(10, 50), s.At(100, 50), s.At(190, 50)) : default;

    private Task Start() => _viewModel.StartRemoveBackgroundCommand.ExecuteAsync(null);

    private Task Apply(SubjectEffect effect) => _viewModel.ApplyToSubjectCommand.ExecuteAsync(effect);

    private void Click(double x, double y, KeyModifiers modifiers = KeyModifiers.None)
    {
        _input.PointerPressed(new CanvasPointer(x, y, false, modifiers, 1));
        _input.PointerReleased(new CanvasPointer(x, y, false, modifiers, 0));
    }

    private async Task Settled()
    {
        for (var i = 0; i < 500 && _viewModel.IsMarkingBackground; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.False(_viewModel.IsMarkingBackground);
    }

    [Fact]
    public async Task One_click_marks_what_is_not_the_subject_and_another_one_hides_it()
    {
        await Start();
        Assert.True(_viewModel.IsRemovingBackground);
        Assert.False(_viewModel.MarksByColor);
        Assert.Equal((255, 0, 255), Marked());
        Assert.Equal(1, _document.History.UndoCount);

        await _viewModel.RemoveSelectedCommand.ExecuteAsync(null);
        Assert.Equal((255, 0, 255), (Hidden(0, 10), Hidden(0, 100), Hidden(0, 190)));
        Assert.Equal((40, 80, 120), (At(10, 50).B, At(10, 50).G, At(10, 50).R));
        _viewModel.Undo();
        Assert.True(_viewModel.IsRemovingBackground);
        Assert.False(_viewModel.HasHidden);
    }

    [Fact]
    public async Task The_mark_is_corrected_with_the_brush_and_keeps_it_when_the_way_of_finding_changes()
    {
        await Start();
        _viewModel.SelectedCorrection = _viewModel.Corrections[1];
        Assert.True(_viewModel.CorrectsWithBrush);
        _viewModel.BrushSize = 20;
        Click(100, 50);
        Click(10, 50, KeyModifiers.Alt);
        await Settled();
        Assert.Equal((0, 255, 255), Marked());
        Assert.Equal(0, _document.Selection!.At(100, 75));
        Assert.Equal(1, _document.History.UndoCount);

        // The whole picture has one colour: by its colour it is all background, except for what was painted.
        _viewModel.SelectedBackgroundMethod = _viewModel.BackgroundMethods.Single(m => m.Value == BackgroundMethod.Color);
        await Settled();
        Assert.True(_viewModel.MarksByColor);
        Assert.Equal((0, 255, 255), Marked());
        Assert.Equal(255, _document.Selection!.At(100, 75));

        _viewModel.SelectedBackgroundMethod = _viewModel.BackgroundMethods.Single(m => m.Value == BackgroundMethod.Subject);
        await Settled();
        Assert.Equal((0, 255, 255), Marked());
        Assert.Equal(0, _document.Selection!.At(100, 75));
        Assert.Equal((1, 1), (_finder.Times, _document.History.UndoCount));
    }

    [Fact]
    public async Task A_stroke_of_the_brush_marks_all_its_way()
    {
        await Start();
        _viewModel.SelectedCorrection = _viewModel.Corrections[1];
        _viewModel.BrushSize = 10;
        _input.PointerPressed(new CanvasPointer(80, 20, false, KeyModifiers.None, 1));
        _input.PointerMoved(new CanvasPointer(120, 20, false, KeyModifiers.None, 0), true);
        Assert.Equal(0, _document.Selection!.At(100, 20));
        _input.PointerReleased(new CanvasPointer(120, 20, false, KeyModifiers.None, 0));
        await Settled();
        Assert.Equal((255, 255, 0), (_document.Selection!.At(100, 20), _document.Selection.At(80, 20), _document.Selection.At(100, 30)));
    }

    [Theory]
    [InlineData(SubjectProblem.Missing, "The part that finds")]
    [InlineData(SubjectProblem.LittleMemory, "There is not enough free memory")]
    [InlineData(SubjectProblem.NotFound, "Nothing stands out")]
    [InlineData(SubjectProblem.Failed, "The subject could not be found")]
    public async Task Without_the_model_the_background_is_marked_by_its_colour_and_it_says_why(SubjectProblem problem, string message)
    {
        _finder.Problem = problem;
        await Start();
        Assert.True(_viewModel.MarksByColor);
        Assert.Equal((255, 255, 255), Marked());
        Assert.StartsWith(message, _viewModel.StatusMessage, StringComparison.Ordinal);

        _viewModel.SelectedBackgroundMethod = _viewModel.BackgroundMethods.Single(m => m.Value == BackgroundMethod.Subject);
        for (var i = 0; i < 300 && !_viewModel.MarksByColor; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(_viewModel.MarksByColor);
        Assert.Equal(2, _finder.Times);
    }

    [Fact]
    public async Task Cancelling_leaves_everything_as_it_was()
    {
        _finder.Waits = true;
        var working = Start();
        for (var i = 0; i < 300 && _viewModel.BusyProgress is null; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.Equal(0.5, _viewModel.BusyProgress);
        _viewModel.CancelBusyCommand.Execute(null);
        await working;
        Assert.False(_viewModel.IsBusy);
        Assert.False(_viewModel.IsRemovingBackground);
        Assert.Null(_document.Selection);
        Assert.Equal(0, _document.History.UndoCount);

        working = Apply(SubjectEffect.GrayBackground);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        _viewModel.CancelBusyCommand.Execute(null);
        await working;
        Assert.Equal(0, _document.History.UndoCount);
    }

    [Fact]
    public async Task The_effects_reach_only_their_part_and_look_for_the_subject_once()
    {
        await Apply(SubjectEffect.GrayBackground);
        var gray = At(10, 50);
        Assert.Equal((gray.R, gray.R), (gray.G, gray.B));
        Assert.Equal((120, 80, 40), At(100, 50));
        Assert.Null(_document.Selection);
        Assert.Equal(1, _document.History.UndoCount);
        _viewModel.Undo();
        Assert.Equal((120, 80, 40), At(10, 50));

        await Apply(SubjectEffect.BrightenSubject);
        Assert.True(At(100, 50).G > 85);
        Assert.Equal((120, 80, 40), At(10, 50));
        await Apply(SubjectEffect.BlurBackground);
        Assert.Equal(1, _finder.Times);

        // Painting changes what the photo shows.
        _viewModel.SelectedTool = _viewModel.Tools.Single(t => t.Kind == RasterToolKind.Brush);
        Click(30, 30);
        await Apply(SubjectEffect.GrayBackground);
        Assert.Equal(2, _finder.Times);
    }

    [Fact]
    public async Task An_effect_uses_the_corrected_mark_and_takes_it_away_in_the_same_step()
    {
        await Start();
        _viewModel.SelectedCorrection = _viewModel.Corrections[1];
        _viewModel.BrushSize = 30;
        Click(100, 50);
        await Settled();
        await Apply(SubjectEffect.GrayBackground);
        Assert.Equal(At(100, 50).R, At(100, 50).B);
        Assert.Equal((120, 80, 40), At(100, 90));
        Assert.Null(_document.Selection);
        Assert.False(_viewModel.IsRemovingBackground);
        Assert.Equal(2, _document.History.UndoCount);

        _viewModel.Undo();
        Assert.True(_viewModel.IsRemovingBackground);
        Assert.Equal((120, 80, 40), At(100, 50));
        _viewModel.DeselectCommand.Execute(null);
        await Apply(SubjectEffect.GrayBackground);
        Assert.Equal(At(100, 50).R, At(100, 50).B);
        Assert.Equal(1, _finder.Times);
    }

    [Fact]
    public async Task A_mark_that_was_undone_is_not_used_again()
    {
        await _viewModel.StartRemoveBackgroundCommand.ExecuteAsync(BackgroundMethod.Color);
        await _viewModel.RemoveSelectedCommand.ExecuteAsync(null);
        _viewModel.Undo();
        _viewModel.Undo();
        await Apply(SubjectEffect.GrayBackground);
        Assert.Equal((120, 80, 40), At(100, 50));
        Assert.Equal(1, _finder.Times);
    }

    [Fact]
    public async Task Leaving_the_effect_brings_back_the_mark()
    {
        _dialogs.DialogAnswers.Clear();
        await Start();
        var before = (byte[])_document.Layers[0].Pixels.Pixels.Clone();
        await Apply(SubjectEffect.BrightenSubject);
        Assert.Equal(before, _document.Layers[0].Pixels.Pixels);
        Assert.True(_viewModel.IsRemovingBackground);
        Assert.Equal((255, 0, 255), Marked());
        Assert.Equal(1, _document.History.UndoCount);
    }

    [Fact]
    public async Task The_subject_goes_to_its_own_layer_without_erasing_anything()
    {
        await Apply(SubjectEffect.NewLayer);
        Assert.Equal(2, _document.Layers.Count);
        Assert.Same(_document.Layers[1], _viewModel.SelectedLayer);
        Assert.Equal("Subject", _document.Layers[1].Name);
        Assert.Equal((0, 255), (Hidden(0, 10), Hidden(0, 100)));
        Assert.Equal((255, 0), (Hidden(1, 10), Hidden(1, 100)));
        Assert.Equal(_document.Layers[0].Pixels.Pixels, _document.Layers[1].Pixels.Pixels);
        Assert.Equal(1, _document.History.UndoCount);
        _viewModel.Undo();
        Assert.Single(_document.Layers);
        Assert.Null(_document.Layers[0].Mask);
    }

    [Fact]
    public async Task An_effect_without_the_model_leaves_the_mark_by_colour_to_be_checked()
    {
        _finder.Problem = SubjectProblem.LittleMemory;
        await Apply(SubjectEffect.GrayBackground);
        Assert.True(_viewModel.MarksByColor);
        Assert.Equal((120, 80, 40), At(10, 50));
        Assert.StartsWith("The subject could not be found by itself", _viewModel.StatusMessage, StringComparison.Ordinal);
        await Apply(SubjectEffect.GrayBackground);
        Assert.Equal(At(10, 50).R, At(10, 50).B);
    }

    [Fact]
    public async Task Only_the_selected_layer_is_looked_at()
    {
        _document.Layers.Add(new RasterLayer("Above", new PixelBuffer(Width, Height)));
        await Start();
        await _viewModel.RemoveSelectedCommand.ExecuteAsync(null);
        Assert.Null(_document.Layers[1].Mask);
        Assert.NotNull(_document.Layers[0].Mask);
    }
}
