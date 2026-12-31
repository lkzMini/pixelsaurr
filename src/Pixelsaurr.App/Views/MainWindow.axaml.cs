using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;

namespace Pixelsaurr.App.Views;

public partial class MainWindow : Window
{
    private bool _closeConfirmed;
    private bool _confirmingClose;
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(7) };

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(ValueSlider.AdjustingEvent, (_, _) => ViewModel?.ActiveDocument?.Document.History.EndMerge());
        AddHandler(KeyDownEvent, OnKeyDownAnywhere, Avalonia.Interactivity.RoutingStrategies.Bubble);
        _noticeTimer.Tick += (_, _) => ViewModel?.DismissNoticeCommand.Execute(null);
    }

    /// <summary>
    /// Tool keys (B, E, [, ]…) also work when the canvas lost focus, e.g. after a dialog or a click on a panel,
    /// unless the key is typed into an editable control (text box, numeric field, editable combo).
    /// </summary>
    private void OnKeyDownAnywhere(object? sender, KeyEventArgs e)
    {
        if (e.Handled || !KeyRouting.ShouldForwardToTool(e.Source, e.KeyModifiers))
        {
            return;
        }

        switch (ViewModel?.ActiveDocument)
        {
            case ICanvasInputHandler canvasHandler:
                canvasHandler.KeyDown(e);
                break;
            case IKeyInputHandler keyHandler:
                keyHandler.KeyDown(e);
                break;
        }
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        BindShortcuts(viewModel);
        viewModel.ExitRequested += (_, _) => Close();
        viewModel.RecentFiles.CollectionChanged += (_, _) => RebuildRecentMenu(viewModel);
        Localizer.Instance.LanguageChanged += (_, _) => RebuildRecentMenu(viewModel);
        RebuildRecentMenu(viewModel);
        viewModel.PropertyChanged += (_, e) =>
        {
            // Every new notice stays for its whole time.
            if (e.PropertyName == nameof(MainWindowViewModel.Notice))
            {
                _noticeTimer.Stop();
                if (viewModel.Notice.Length > 0)
                {
                    _noticeTimer.Start();
                }
            }
        };
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || ViewModel is not { } viewModel)
        {
            return;
        }

        e.Cancel = true;
        if (_confirmingClose)
        {
            return;
        }

        _confirmingClose = true;
        try
        {
            if (await viewModel.ConfirmCloseAllAsync())
            {
                _closeConfirmed = true;
                Close();
            }
        }
        finally
        {
            _confirmingClose = false;
        }
    }

    private void BindShortcuts(MainWindowViewModel viewModel)
    {
        var commands = new Dictionary<ShortcutCommand, ICommand>
        {
            [ShortcutCommand.NewImage] = viewModel.NewImageCommand,
            [ShortcutCommand.NewIllustration] = viewModel.NewIllustrationCommand,
            [ShortcutCommand.NewVideo] = viewModel.NewVideoCommand,
            [ShortcutCommand.Open] = viewModel.OpenCommand,
            [ShortcutCommand.Save] = viewModel.SaveCommand,
            [ShortcutCommand.SaveAs] = viewModel.SaveAsCommand,
            [ShortcutCommand.CloseTab] = viewModel.CloseTabCommand,
            [ShortcutCommand.Exit] = viewModel.ExitCommand,
            [ShortcutCommand.Undo] = viewModel.UndoCommand,
            [ShortcutCommand.Redo] = viewModel.RedoCommand,
            [ShortcutCommand.Settings] = viewModel.ShowSettingsCommand,
            [ShortcutCommand.NextTab] = viewModel.NextTabCommand,
            [ShortcutCommand.PreviousTab] = viewModel.PreviousTabCommand,
            [ShortcutCommand.Shortcuts] = viewModel.ShowShortcutsCommand,
            [ShortcutCommand.Export] = new ForwardCommand(() => viewModel.ActiveExport),
            [ShortcutCommand.ZoomIn] = Canvas(c => c.ZoomInCommand),
            [ShortcutCommand.ZoomOut] = Canvas(c => c.ZoomOutCommand),
            [ShortcutCommand.FitToScreen] = Canvas(c => c.FitToScreenCommand),
            [ShortcutCommand.ActualSize] = Canvas(c => c.ActualSizeCommand),
            [ShortcutCommand.ToggleRulers] = Raster(r => r.ToggleRulersCommand),
            [ShortcutCommand.DuplicateLayer] = Canvas(c => c.DuplicateCommand),
            [ShortcutCommand.MergeDown] = Raster(r => r.MergeDownCommand),
            [ShortcutCommand.ResizeImage] = Raster(r => r.ResizeImageCommand),
            [ShortcutCommand.CanvasSize] = Raster(r => r.CanvasSizeCommand),
            [ShortcutCommand.SelectAll] = Canvas(c => c.SelectAllCommand),
            [ShortcutCommand.Deselect] = Canvas(c => c.DeselectCommand),
            [ShortcutCommand.InvertSelection] = Raster(r => r.InvertSelectionCommand),
            [ShortcutCommand.ClearSelection] = Canvas(c => c.ClearSelectionCommand),
            [ShortcutCommand.Group] = Canvas(c => c.GroupCommand),
            [ShortcutCommand.Ungroup] = Canvas(c => c.UngroupCommand),
            [ShortcutCommand.BringForward] = Vector(v => v.BringForwardCommand),
            [ShortcutCommand.SendBackward] = Vector(v => v.SendBackwardCommand),
            [ShortcutCommand.BringToFront] = Vector(v => v.BringToFrontCommand),
            [ShortcutCommand.SendToBack] = Vector(v => v.SendToBackCommand),
            [ShortcutCommand.ImportMedia] = new ForwardCommand(() => viewModel.ActiveDocument is VideoDocumentViewModel v ? v.ImportCommand : null),
            [ShortcutCommand.AddPicture] = Canvas(c => c.AddPictureCommand),
            [ShortcutCommand.Cut] = Canvas(c => c.CutCommand),
            [ShortcutCommand.Copy] = Canvas(c => c.CopyCommand),
            [ShortcutCommand.Paste] = Canvas(c => c.PasteCommand),
        };

        ICommand Canvas(Func<ICanvasDocument, ICommand> pick) =>
            new ForwardCommand(() => viewModel.ActiveDocument is ICanvasDocument c ? pick(c) : null);

        ICommand Vector(Func<VectorDocumentViewModel, ICommand> pick) =>
            new ForwardCommand(() => viewModel.ActiveDocument is VectorDocumentViewModel v ? pick(v) : null);

        ICommand Raster(Func<RasterDocumentViewModel, ICommand> pick) =>
            new ForwardCommand(() => viewModel.ActiveDocument is RasterDocumentViewModel r ? pick(r) : null);

        KeyBindings.Clear();
        foreach (var shortcut in ShortcutCatalog.All)
        {
            var command = commands[shortcut.Command];
            if (KeyRouting.BelongsToTextFields(shortcut.Gesture))
            {
                command = KeyRouting.GuardForTextFields(command, () => FocusManager?.GetFocusedElement());
            }

            KeyBindings.Add(new KeyBinding { Gesture = shortcut.Gesture, Command = command });
            if (this.FindControl<MenuItem>("Menu" + shortcut.Command) is { InputGesture: null } item)
            {
                item.InputGesture = shortcut.Gesture;
            }
        }
    }

    private void RebuildRecentMenu(MainWindowViewModel viewModel)
    {
        RecentMenu.Items.Clear();
        foreach (var recent in viewModel.RecentFiles)
        {
            var item = new MenuItem
            {
                Header = recent.Path,
                Command = viewModel.OpenRecentCommand,
                CommandParameter = recent.Path,
                IsEnabled = recent.Exists,
            };
            Hint.SetTip(item, Localizer.Instance["Tip_RecentFile"]);
            Hint.SetWhy(item, Localizer.Instance["Why_FileMissing"]);
            RecentMenu.Items.Add(item);
        }

        if (viewModel.RecentFiles.Count == 0)
        {
            RecentMenu.Items.Add(new MenuItem { Header = Localizer.Instance["Menu_RecentEmpty"], IsEnabled = false });
        }
    }

    private static void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.TryGetFiles() is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (ViewModel is not { } viewModel || e.DataTransfer.TryGetFiles() is not { } items)
        {
            return;
        }

        var paths = items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList();
        var overCanvas = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<IDocumentCanvas>().Any() == true;
        await viewModel.DropPathsAsync(paths, overCanvas);
    }
}
