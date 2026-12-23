using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Imaging;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>
/// Removing the background: the app marks what looks like it, with a model or by its colours, and until it is removed the
/// mark follows its settings and what is corrected by hand (docs/DECISIONS.md D-057 and D-058). It is a single undo step.
/// </summary>
public sealed partial class RasterDocumentViewModel
{
    /// <summary>With a large photo, the exact mark is made when the settings have been still for this long.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(120);

    private readonly Queue<BackgroundCorrection> _backgroundCorrections = new();

    /// <summary>Already painted, but not in the mark yet.</summary>
    private readonly List<MarkStroke> _pendingStrokes = [];
    private BackgroundMarking? _marking;
    private Task _markingWork = Task.CompletedTask;
    private bool _markingIsStale;
    private bool _syncingBackground;
    private bool _committingMark;
    private (SKPath Path, SKImage Area)? _markPreview;
    private (RasterSelection Selection, SKImage Area)? _markedArea;

    /// <summary>Something added to the mark or taken away from it by hand, to be looked for in the picture.</summary>
    private sealed record BackgroundCorrection(SelectionMode Mode, Func<PixelBuffer, RasterSelection?> Find);

    /// <summary>A background that was marked. It is kept after removing it, in case that is undone.</summary>
    private sealed class BackgroundMarking(BackgroundMarkSettings settings)
    {
        private LayerState[]? _picture;

        public BackgroundMarkSettings Settings { get; set; } = settings;

        public int Suggested { get; set; } = settings.Tolerance;

        /// <summary>What the model said, once it was asked.</summary>
        public byte[]? Subject { get; set; }

        public BackgroundMap? Map { get; private set; }

        public BackgroundCorrections? Corrections { get; set; }

        /// <summary>The selection it gave: while it is the one of the document, this is what is being adjusted.</summary>
        public RasterSelection? Result { get; set; }

        public bool Knows(LayerState[] picture) => _picture is not null && _picture.SequenceEqual(picture.SelectMany(Comparable));

        public void Learn(LayerState[] picture, BackgroundMap? map) => (_picture, Map) = ([.. picture.SelectMany(Comparable)], map);

        /// <summary>The picture changed, or it is not needed for now: the map takes as much as two selections.</summary>
        public void ForgetPicture() => (_picture, Map) = (null, null);

        // The pieces outside the canvas are listed anew each time, and do not count here.
        private static IEnumerable<LayerState> Comparable(LayerState state) => state is FolderState folder
            ? [folder with { Children = [] }, .. folder.Children.SelectMany(Comparable), folder with { Children = [], IsVisible = false }]
            : [state with { Outside = null }];
    }

    public IReadOnlyList<Choice<BackgroundMethod>> BackgroundMethods { get; } =
        [.. Enum.GetValues<BackgroundMethod>().Select(m => new Choice<BackgroundMethod>(m, Localizer.Instance["Method_" + m]))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MarksByColor), nameof(ShowColorOptions))]
    public partial Choice<BackgroundMethod>? SelectedBackgroundMethod { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MarksByColor), nameof(CorrectsWithBrush), nameof(ShowBrushOptions), nameof(ShowColorOptions))]
    public partial bool IsRemovingBackground { get; set; }

    /// <summary>The mark comes from the colours, with their own tolerance.</summary>
    public bool MarksByColor => IsRemovingBackground && Method == BackgroundMethod.Color;

    public IReadOnlyList<CorrectionChoice> Corrections { get; } = [new(false, "Wand"), new(true, "Brush")];

    /// <summary>The mark is corrected by painting over it, instead of by clicking on areas.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CorrectsWithBrush), nameof(ShowBrushOptions), nameof(ShowColorOptions))]
    public partial CorrectionChoice? SelectedCorrection { get; set; }

    public bool CorrectsWithBrush => IsRemovingBackground && SelectedCorrection?.WithBrush == true;

    private BackgroundMethod Method => SelectedBackgroundMethod?.Value ?? BackgroundMethod.Subject;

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

    private BackgroundMarkSettings BackgroundSettings => new(Method, (int)BackgroundTolerance, BackgroundConnected, (int)BackgroundTrim, SelectionSoftness);

    [RelayCommand]
    private async Task StartRemoveBackground(BackgroundMethod? method)
    {
        LeaveEmptyLayer();
        if (!CanEdit || PaintableLayer() is not { } layer)
        {
            return;
        }

        FinishGesture();
        var byColor = method == BackgroundMethod.Color;
        var found = byColor ? new Separation(null, null) : await SeparateAsync(layer);
        if (found is not null)
        {
            await MarkBackgroundAsync(found.Subject);
            SayWhyByColor(found);
        }
    }

    /// <summary>Marks what is not <paramref name="subject"/>; without one, what has the colours of the edges.</summary>
    private async Task MarkBackgroundAsync(byte[]? subject)
    {
        SelectedTool = Tools.First(t => t.Kind == RasterToolKind.Wand);
        _marking = null;
        IsRemovingBackground = false;
        await _markingWork;
        var (states, picture, width, height) = (SeenLayers(), Picture(), _document.Width, _document.Height);
        var method = subject is null ? BackgroundMethod.Color : BackgroundMethod.Subject;
        var settings = new BackgroundMarkSettings(method, BackgroundMap.WhenUnsure, ConnectedOnly: true, UsualTrim(method), Softness: 0);
        BackgroundMap? map = null;
        _working = true;
        try
        {
            var marked = await Task.Run(() =>
            {
                if (subject is null)
                {
                    map = BackgroundMap.Of(picture());
                    settings = settings with { Tolerance = map?.SuggestedTolerance ?? BackgroundMap.WhenUnsure };
                }

                return BackgroundMark.Build(width, height, map, subject, null, settings);
            });
            _marking = new BackgroundMarking(settings) { Result = marked, Subject = subject };
            if (subject is null)
            {
                _marking.Learn(states, map);
            }
        }
        finally
        {
            _working = false;
        }

        CommitMark(_marking);
    }

    /// <summary>By its colours, the edge of the subject keeps some of the background; the model already leaves it transparent.</summary>
    private static int UsualTrim(BackgroundMethod method) => method == BackgroundMethod.Color ? 1 : 0;

    partial void OnSelectedBackgroundMethodChanged(Choice<BackgroundMethod>? value)
    {
        if (IsRemovingBackground && !_syncingBackground && value is not null)
        {
            _ = ChangeMethodAsync(value.Value);
        }
    }

    /// <summary>The same mark made in the other way, with what was corrected by hand.</summary>
    private async Task ChangeMethodAsync(BackgroundMethod method)
    {
        if (_marking is not { } marking)
        {
            return;
        }

        if (method == BackgroundMethod.Subject && marking.Subject is null)
        {
            await _markingWork;
            var found = CanEdit && PaintableLayer() is { } layer ? await SeparateAsync(layer) : null;
            if (!IsCurrent(marking))
            {
                return;
            }

            if (found?.Subject is null)
            {
                _syncingBackground = true;
                SelectedBackgroundMethod = BackgroundMethods.First(m => m.Value == BackgroundMethod.Color);
                _syncingBackground = false;
                SayWhyByColor(found);
                return;
            }

            marking.Subject = found.Subject;
        }

        _syncingBackground = true;
        BackgroundTrim = UsualTrim(method);
        _syncingBackground = false;
        await UpdateMarkAsync();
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
        var (tolerance, connected) = MarksByColor ? ((int)BackgroundTolerance, BackgroundConnected) : ((int)FillTolerance, FillContiguous);
        _backgroundCorrections.Enqueue(new BackgroundCorrection(mode, picture => connected
            ? BackgroundMap.Around(picture, x, y, tolerance)
            : ColorSelection.Similar(picture, x, y, tolerance, contiguous: false)));
        return UpdateMarkAsync();
    }

    /// <summary>Adds what was painted to the mark, or takes it away.</summary>
    public async Task BrushBackgroundAsync(MarkStroke stroke)
    {
        if (!IsRemovingBackground)
        {
            return;
        }

        _pendingStrokes.Add(stroke);
        _backgroundCorrections.Enqueue(new BackgroundCorrection(stroke.Adds ? SelectionMode.Add : SelectionMode.Subtract,
            picture => Selections.FromStroke(stroke.Path, stroke.Width, picture.Width, picture.Height)));
        await UpdateMarkAsync();
        _pendingStrokes.Remove(stroke);
        RedrawOverlay();
    }

    private IEnumerable<MarkStroke> MarkStrokes() => Tool is WandTool { Stroke: { } stroke } ? _pendingStrokes.Append(stroke) : _pendingStrokes;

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
                var (states, picture, corrections, settings) = (SeenLayers(), Picture(), _backgroundCorrections.ToArray(), BackgroundSettings);
                _backgroundCorrections.Clear();
                if (settings.Method == BackgroundMethod.Color && !marking.Knows(states))
                {
                    var isFirst = marking.Map is null && marking.Settings.Method != BackgroundMethod.Color && marking.Suggested == marking.Settings.Tolerance;
                    marking.Learn(states, await Task.Run(() => BackgroundMap.Of(picture())));
                    if (isFirst && marking.Map is { } first)
                    {
                        marking.Suggested = first.SuggestedTolerance;
                        settings = settings with { Tolerance = first.SuggestedTolerance };
                        _syncingBackground = true;
                        (SuggestedTolerance, BackgroundTolerance) = (first.SuggestedTolerance, first.SuggestedTolerance);
                        _syncingBackground = false;
                    }
                }

                var (map, subject) = (marking.Map, marking.Subject);
                if (corrections.Length > 0)
                {
                    marking.Corrections = await Task.Run(() => Correct(marking.Corrections, picture(), corrections));
                }

                if (step > 1)
                {
                    var preview = await Task.Run(() => PreviewOf(BackgroundMark.Build(width, height, map, subject, marking.Corrections, settings, step), step));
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

                var marked = await Task.Run(() => BackgroundMark.Build(width, height, map, subject, marking.Corrections, settings));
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
            _backgroundCorrections.Clear();
            RedrawOverlay();
        }
    }

    private static BackgroundCorrections? Correct(BackgroundCorrections? corrections, PixelBuffer picture, BackgroundCorrection[] added)
    {
        foreach (var correction in added)
        {
            if (correction.Find(picture) is { } area)
            {
                corrections = BackgroundCorrections.With(corrections, area, correction.Mode);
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
        SelectedBackgroundMethod = BackgroundMethods.First(m => m.Value == marking.Settings.Method);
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
            KeepSeparation();
        }

        await RemoveAsync(selection => selection, description);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task KeepSelected() => RemoveAsync(selection => Selections.Invert(selection, selection.Width, selection.Height), "Doc_KeepSelected");

    private async Task RemoveAsync(Func<RasterSelection, RasterSelection?> part, string description)
    {
        if (!CanEdit || _document.Selection is not { } selection || ChangeableItem() is not { } layer)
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
