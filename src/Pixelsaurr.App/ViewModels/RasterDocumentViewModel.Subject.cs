using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App.ViewModels;

/// <summary>How the mark of the background is corrected by hand.</summary>
public sealed record CorrectionChoice(bool WithBrush, string Icon)
{
    public string Help => Localizer.Instance[WithBrush ? "Correct_Brush" : "Correct_Click"];
}

/// <summary>What can be done once the subject is told from the background, besides removing the background.</summary>
public enum SubjectEffect
{
    BlurBackground,
    GrayBackground,
    BrightenSubject,
    NewLayer,
}

/// <summary>Telling the subject of the selected layer from its background, once for all that is done with it.</summary>
public sealed partial class RasterDocumentViewModel
{
    /// <summary>What was found last, and in which pixels.</summary>
    private (PixelBuffer Pixels, byte[] Subject)? _separation;

    /// <summary>What the user left after correcting it, which is worth more.</summary>
    private (PixelBuffer Pixels, byte[] Subject)? _corrected;

    /// <summary>The picture is being changed in a way that leaves the subject where it is.</summary>
    private bool _keepsSeparation;

    /// <summary>What finds the subject; the tests and the captures have their own.</summary>
    public ISubjectFinder SubjectFinder { get; set; } = Imaging.SubjectFinder.Bundled;

    /// <summary>The subject, or why there is none.</summary>
    private sealed record Separation(byte[]? Subject, SubjectProblem? Problem);

    /// <summary>Null when it was cancelled. It is only looked for again when the pixels of the layer changed.</summary>
    private async Task<Separation?> SeparateAsync(RasterLayer layer)
    {
        if (_separation is { } known && known.Pixels == layer.Pixels)
        {
            return new Separation(known.Subject, null);
        }

        var state = LayerState.Of(layer) with { IsVisible = true, Opacity = 1, BlendMode = BlendMode.Normal, Effects = null, Outside = null };
        var (width, height) = (_document.Width, _document.Height);
        var progress = new Progress<double>(p => BusyProgress = IsBusy ? p : null);
        var found = await RunBusyAsync(Loc["Busy_Subject"], token =>
        {
            try
            {
                return new Separation(SubjectFinder.Find(state.Mask is null ? state.Pixels : Compositor.Flatten([state], width, height), progress, token), null);
            }
            catch (SubjectException e)
            {
                Log.Error("Looking for the subject", e);
                return new Separation(null, e.Problem);
            }
        });
        if (found?.Subject is { } subject)
        {
            (_separation, _corrected) = ((layer.Pixels, subject), null);
        }

        return found;
    }

    private void SayWhyByColor(Separation? separation)
    {
        if (separation?.Problem is { } problem)
        {
            Say("Status_Subject" + problem);
        }
    }

    private void KeepSeparation()
    {
        if (_document.Selection is { } background && SelectedLayer is { } layer)
        {
            _corrected = (layer.Pixels, Array.ConvertAll(background.Mask, b => (byte)(255 - b)));
        }
    }

    private void ForgetSeparation(RasterLayer layer)
    {
        if (_keepsSeparation)
        {
            return;
        }

        _separation = _separation?.Pixels == layer.Pixels ? null : _separation;
        _corrected = _corrected?.Pixels == layer.Pixels ? null : _corrected;
    }

    /// <summary>With the mark on the screen, or else with the subject that is found by itself.</summary>
    [RelayCommand]
    private async Task ApplyToSubject(SubjectEffect effect)
    {
        var isMarked = IsRemovingBackground;
        await _markingWork;
        if (!isMarked)
        {
            LeaveEmptyLayer();
        }

        if (!CanEdit || PaintableLayer() is not { } layer)
        {
            return;
        }

        FinishGesture();
        await _markingWork;
        if (isMarked)
        {
            KeepSeparation();
        }

        var background = isMarked ? _document.Selection : await BackgroundAsync(layer);
        if (background is null)
        {
            return;
        }

        (_keepsSeparation, _hidesMark) = (true, true);
        RedrawOverlay();
        try
        {
            var done = effect switch
            {
                SubjectEffect.BlurBackground => await AdjustAsync(layer, AdjustmentKind.BlurBackground, background, "Adjust_BlurBackground", isMarked),
                SubjectEffect.GrayBackground => await AdjustAsync(layer, AdjustmentKind.Grayscale, background, "Adjust_GrayBackground", isMarked),
                SubjectEffect.BrightenSubject => await Task.Run(() => Selections.Invert(background, background.Width, background.Height)) is { } subject
                    && await AdjustAsync(layer, AdjustmentKind.BrightenSubject, subject, "Adjust_BrightenSubject", isMarked),
                _ => await SubjectToLayerAsync(layer, background, isMarked),
            };
            if (done)
            {
                Say("Status_" + effect);
            }
        }
        finally
        {
            (_keepsSeparation, _hidesMark) = (false, false);
            RedrawOverlay();
        }
    }

    /// <summary>
    /// The background of a layer, without marking it. When the model cannot be used it is marked by its colours, to be
    /// looked at before doing anything with it: null then, and when it was cancelled.
    /// </summary>
    private async Task<RasterSelection?> BackgroundAsync(RasterLayer layer)
    {
        var subject = _corrected is { } corrected && corrected.Pixels == layer.Pixels ? corrected.Subject : null;
        if (subject is null)
        {
            var found = await SeparateAsync(layer);
            if (found is { Problem: SubjectProblem.NotFound })
            {
                Say("Status_NoSubject");
                return null;
            }

            if (found is { Subject: null })
            {
                await MarkBackgroundAsync(null);
                Say("Status_CheckMark");
            }

            subject = found?.Subject;
        }

        var (width, height) = (_document.Width, _document.Height);
        var settings = new BackgroundMarkSettings(BackgroundMethod.Subject, 0, ConnectedOnly: true, Trim: 0, Softness: 0);
        _working = true;
        try
        {
            return subject is null ? null : await Task.Run(() => BackgroundMark.Build(width, height, null, subject, null, settings));
        }
        finally
        {
            _working = false;
        }
    }

    /// <summary>The subject goes to a layer above and is hidden in its own: nothing is erased from either.</summary>
    private async Task<bool> SubjectToLayerAsync(RasterLayer layer, RasterSelection background, bool leavesMark)
    {
        const string Description = "Doc_SubjectLayer";
        _working = true;
        try
        {
            var mask = layer.Mask;
            var parts = await Task.Run(() => Selections.Invert(background, background.Width, background.Height) is { } subject
                ? (Pixels: layer.Pixels.Clone(), Above: LayerMask.Hiding(mask, background), Below: LayerMask.Hiding(mask, subject))
                : default);
            if (parts.Pixels is null)
            {
                return false;
            }

            var copy = layer.Another(Loc["Doc_SubjectLayerName"], parts.Pixels, [], parts.Above);
            copy.Effects = null;
            copy.IsMaskOn = true;
            var steps = PrepareMask(layer, Description);
            List<IUndoableCommand> rest =
            [
                new SetMaskCommand(layer, parts.Below, Description),
                new ReplaceLayersCommand(_document, _document.Tree.InsertAbove(layer, new LayerNode(copy)), _document.Width, _document.Height, Description),
            ];
            if (leavesMark)
            {
                rest.Add(new SetSelectionCommand(_document, null, Description));
            }

            rest.ForEach(s => s.Execute());
            Record(new CompositeCommand(Description, [.. steps, .. rest]));
            SelectedLayer = copy;
            SelectedTool = Tools.First(t => t.Kind == RasterToolKind.Move);
            return true;
        }
        finally
        {
            _working = false;
        }
    }
}
