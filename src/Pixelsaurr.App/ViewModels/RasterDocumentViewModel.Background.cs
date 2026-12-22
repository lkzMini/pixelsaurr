using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>
/// Removing the background: the app marks what looks like it, and until it is removed the mark follows its settings and
/// the clicks of the wand (docs/DECISIONS.md D-057). All of it is a single undo step.
/// </summary>
public sealed partial class RasterDocumentViewModel
{
    /// <summary>With a large photo, the exact mark is made when the settings have been still for this long.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(120);

    private readonly Queue<BackgroundClick> _backgroundClicks = new();
    private BackgroundMarking? _marking;
    private Task _markingWork = Task.CompletedTask;
    private bool _markingIsStale;
    private bool _syncingBackground;
    private bool _committingMark;
    private (SKPath Path, SKImage Area)? _markPreview;
    private (RasterSelection Selection, SKImage Area)? _markedArea;

    /// <summary>A click of the wand, with the settings it was made with.</summary>
    private sealed record BackgroundClick(int X, int Y, SelectionMode Mode, int Tolerance, bool ConnectedOnly);

    /// <summary>A background that was marked. It is kept after removing it, in case that is undone.</summary>
    private sealed class BackgroundMarking(BackgroundMarkSettings settings)
    {
        private LayerState[]? _picture;

        public BackgroundMarkSettings Settings { get; set; } = settings;

        public int Suggested { get; } = settings.Tolerance;

        public BackgroundMap? Map { get; private set; }

        public BackgroundCorrections? Corrections { get; set; }

        /// <summary>The selection it gave: while it is the one of the document, this is what is being adjusted.</summary>
        public RasterSelection? Result { get; set; }

        public bool Knows(LayerState[] picture) => _picture is not null && _picture.SequenceEqual(picture.Select(Comparable));

        public void Learn(LayerState[] picture, BackgroundMap? map) => (_picture, Map) = ([.. picture.Select(Comparable)], map);

        /// <summary>The picture changed, or it is not needed for now: the map takes as much as two selections.</summary>
        public void ForgetPicture() => (_picture, Map) = (null, null);

        // The pieces outside the canvas are listed anew each time, and do not count here.
        private static LayerState Comparable(LayerState layer) => layer with { Outside = null };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowColorOptions))]
    public partial bool IsRemovingBackground { get; set; }

    /// <summary>How far a colour can be from those of the background.</summary>
    [ObservableProperty]
    public partial double BackgroundTolerance { get; set; } = 16;

    /// <summary>The one chosen for this photo.</summary>
    [ObservableProperty]
    public partial double SuggestedTolerance { get; set; } = 16;

    [ObservableProperty]
    public partial bool BackgroundConnected { get; set; } = true;

    /// <summary>Pixels taken from the edge of what stays, where the colour of the background is mixed in.</summary>
    [ObservableProperty]
    public partial double BackgroundTrim { get; set; } = 1;

    /// <summary>The mark has not caught up with its settings yet.</summary>
    internal bool IsMarkingBackground => !_markingWork.IsCompleted;

    private BackgroundMarkSettings BackgroundSettings => new((int)BackgroundTolerance, BackgroundConnected, (int)BackgroundTrim, SelectionSoftness);

    [RelayCommand]
    private async Task StartRemoveBackground()
    {
        LeaveEmptyLayer();
        if (!CanEdit || PaintableLayer() is null)
        {
            return;
        }

        FinishGesture();
        SelectedTool = Tools.First(t => t.Kind == RasterToolKind.Wand);
        _marking = null;
        IsRemovingBackground = false;
        await _markingWork;
        var (states, picture, width, height) = (SeenLayers(), Picture(), _document.Width, _document.Height);
        var settings = BackgroundSettings with { ConnectedOnly = true };
        _working = true;
        try
        {
            var (map, marked) = await Task.Run(() =>
            {
                var found = BackgroundMap.Of(picture());
                settings = settings with { Tolerance = found?.SuggestedTolerance ?? BackgroundMap.WhenUnsure };
                return (found, BackgroundMark.Build(width, height, found, null, settings));
            });
            _marking = new BackgroundMarking(settings) { Result = marked };
            _marking.Learn(states, map);
        }
        finally
        {
            _working = false;
        }

        CommitMark(_marking);
    }

    partial void OnBackgroundToleranceChanged(double value) => AdjustBackground();

    partial void OnBackgroundConnectedChanged(bool value) => AdjustBackground();

    partial void OnBackgroundTrimChanged(double value) => AdjustBackground();

    private void AdjustBackground()
    {
        if (IsRemovingBackground && !_syncingBackground)
        {
            _ = UpdateMarkAsync();
        }
    }

    private Task CorrectBackgroundAsync(int x, int y, SelectionMode mode)
    {
        _backgroundClicks.Enqueue(new BackgroundClick(x, y, mode, (int)BackgroundTolerance, BackgroundConnected));
        return UpdateMarkAsync();
    }

    /// <summary>Ends when the mark has everything that was asked for.</summary>
    private Task UpdateMarkAsync()
    {
        _markingIsStale = true;
        if (_markingWork.IsCompleted && _marking is { } marking)
        {
            _markingWork = FollowSettingsAsync(marking);
        }

        return _markingWork;
    }

    /// <summary>Follows the settings while they are being changed, skipping those in between.</summary>
    private async Task FollowSettingsAsync(BackgroundMarking marking)
    {
        var (width, height) = (_document.Width, _document.Height);
        var step = BackgroundMark.PreviewStep(width, height);
        try
        {
            while (_markingIsStale && IsCurrent(marking))
            {
                _markingIsStale = false;
                var (states, picture, clicks, settings) = (SeenLayers(), Picture(), _backgroundClicks.ToArray(), BackgroundSettings);
                _backgroundClicks.Clear();
                if (!marking.Knows(states))
                {
                    marking.Learn(states, await Task.Run(() => BackgroundMap.Of(picture())));
                }

                var map = marking.Map;
                if (clicks.Length > 0)
                {
                    marking.Corrections = await Task.Run(() => Correct(marking.Corrections, picture(), clicks));
                }

                if (step > 1)
                {
                    var preview = await Task.Run(() => PreviewOf(BackgroundMark.Build(width, height, map, marking.Corrections, settings, step), step));
                    if (!IsCurrent(marking))
                    {
                        return;
                    }

                    _markPreview = preview;
                    RedrawOverlay();
                    if (!_markingIsStale)
                    {
                        await Task.Delay(SettleTime);
                    }

                    if (_markingIsStale)
                    {
                        continue;
                    }
                }

                var marked = await Task.Run(() => BackgroundMark.Build(width, height, map, marking.Corrections, settings));
                while (!CanEdit)
                {
                    await Task.Delay(SettleTime);
                }

                if (IsCurrent(marking) && !(_markingIsStale && step > 1))
                {
                    (marking.Settings, marking.Result) = (settings, marked);
                    CommitMark(marking);
                }
            }
        }
        finally
        {
            _markPreview = null;
            _backgroundClicks.Clear();
            RedrawOverlay();
        }
    }

    private static BackgroundCorrections? Correct(BackgroundCorrections? corrections, PixelBuffer picture, BackgroundClick[] clicks)
    {
        foreach (var click in clicks)
        {
            var found = click.ConnectedOnly
                ? BackgroundMap.Around(picture, click.X, click.Y, click.Tolerance)
                : ColorSelection.Similar(picture, click.X, click.Y, click.Tolerance, contiguous: false);
            if (found is { } area)
            {
                corrections = BackgroundCorrections.With(corrections, area, click.Mode);
            }
        }

        return corrections;
    }

    private static (SKPath Path, SKImage Area) PreviewOf(RasterSelection? marked, int step)
    {
        var path = Selections.ToPath(marked);
        path.Transform(SKMatrix.CreateScale(step, step));
        return (path, marked is null ? MaskImage.Of(new byte[1], 1, 1) : MaskImage.Of(marked.Mask, marked.Width, marked.Height));
    }

    private bool IsCurrent(BackgroundMarking marking) => _marking == marking && _document.Selection == marking.Result;

    private void CommitMark(BackgroundMarking marking)
    {
        _markPreview = null;
        if (_document.Selection != marking.Result)
        {
            _committingMark = true;
            Execute(new SetSelectionCommand(_document, marking.Result, "Doc_MarkBackground") { Adjustment = marking });
            _committingMark = false;
        }

        // Nothing marked is also a mark that can be adjusted.
        IsRemovingBackground = ActiveTool == RasterToolKind.Wand;
        RedrawOverlay();
    }

    /// <summary>The selection or the tool changed, maybe by undoing: it is seen whether the mark is being adjusted.</summary>
    private void FollowBackgroundMark()
    {
        if (!_committingMark)
        {
            IsRemovingBackground = ActiveTool == RasterToolKind.Wand && _marking is { Result: not null } marking && IsCurrent(marking);
        }
    }

    partial void OnIsRemovingBackgroundChanged(bool value)
    {
        SelectedSelectionMode = SelectionModes.First(m => m.Mode == (value ? SelectionMode.Add : SelectionMode.Replace));
        if (_marking is not { } marking)
        {
            return;
        }

        if (!value)
        {
            _markedArea = null;
            marking.ForgetPicture();
            return;
        }

        _syncingBackground = true;
        (SuggestedTolerance, BackgroundTolerance) = (marking.Suggested, marking.Settings.Tolerance);
        (BackgroundConnected, BackgroundTrim, SelectionSoftness) = (marking.Settings.ConnectedOnly, marking.Settings.Trim, marking.Settings.Softness);
        _syncingBackground = false;
    }

    private SKImage? MarkedArea()
    {
        if (_markPreview is { } preview)
        {
            return preview.Area;
        }

        if (_document.Selection is not { } selection)
        {
            return null;
        }

        if (_markedArea?.Selection != selection)
        {
            _markedArea = (selection, MaskImage.Of(selection.Mask, selection.Width, selection.Height));
        }

        return _markedArea?.Area;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task RemoveSelected()
    {
        var description = "Doc_RemoveSelected";
        if (IsRemovingBackground)
        {
            await _markingWork;
            description = "Doc_RemoveBackground";
        }

        await RemoveAsync(selection => selection, description);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task KeepSelected() => RemoveAsync(selection => Selections.Invert(selection, selection.Width, selection.Height), "Doc_KeepSelected");

    private async Task RemoveAsync(Func<RasterSelection, RasterSelection?> part, string description)
    {
        if (!CanEdit || _document.Selection is not { } selection || PaintableLayer() is not { } layer)
        {
            return;
        }

        _working = true;
        try
        {
            var mask = layer.Mask;
            if (await Task.Run(() => part(selection) is { } removed ? LayerMask.Hiding(mask, removed) : null) is { } hidden)
            {
                var steps = PrepareMask(layer, description);
                List<IUndoableCommand> rest = [new SetMaskCommand(layer, hidden, description), new SetSelectionCommand(_document, null, description)];
                rest.ForEach(s => s.Execute());
                Record(new CompositeCommand(description, [.. steps, .. rest]));
            }
        }
        finally
        {
            _working = false;
        }

        SelectedSelectionMode = SelectionModes[0];
        Say("Status_PartRemoved");
    }
}
