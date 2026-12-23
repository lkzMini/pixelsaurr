using Avalonia;
using Avalonia.Input;
using Avalonia.VisualTree;
using Pixelsaurr.App.Controls;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.App.Views;
using Pixelsaurr.Core.Autosave;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Files;
using Pixelsaurr.Core.Projects;

namespace Pixelsaurr.App.Services;

public sealed class DialogService(Window owner) : IDialogService
{
    private readonly ClipboardService _clipboard = new(() => owner.Clipboard);

    /// <summary>After a dialog closes, keyboard focus goes back to the visible document canvas, never to a panel field.</summary>
    private void FocusCanvas()
    {
        var canvas = owner.GetVisualDescendants().OfType<IDocumentCanvas>().FirstOrDefault(c => c is Visual { IsEffectivelyVisible: true });
        (canvas as InputElement)?.Focus();
    }

    public async Task<IReadOnlyList<string>> PickFilesToOpenAsync()
    {
        var loc = Localizer.Instance;
        static IEnumerable<string> Patterns(IEnumerable<string> extensions) => extensions.Select(e => "*" + e);
        var images = FileTypes.RasterExtensions.Concat(FileTypes.VectorExtensions).ToList();
        var media = FileTypes.VideoExtensions.Concat(FileTypes.AudioExtensions).ToList();

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = loc["Cmd_Open"].TrimEnd('…'),
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType(loc["FileType_Supported"]) { Patterns = [.. Patterns(ProjectFormat.Extensions.Concat(images).Concat(media))] },
                new FilePickerFileType(loc["FileType_Project"]) { Patterns = [.. Patterns(ProjectFormat.Extensions)] },
                new FilePickerFileType(loc["FileType_Images"]) { Patterns = [.. Patterns(images)] },
                new FilePickerFileType(loc["FileType_Media"]) { Patterns = [.. Patterns(media)] },
            ],
        });

        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    public async Task<IReadOnlyList<string>> PickMediaFilesAsync()
    {
        var loc = Localizer.Instance;
        var all = FileTypes.VideoExtensions.Concat(FileTypes.AudioExtensions).Concat(FileTypes.RasterExtensions).Select(e => "*" + e).ToList();
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = loc["Cmd_ImportMedia"].TrimEnd('…'),
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType(loc["FileType_Supported"]) { Patterns = all },
                new FilePickerFileType(loc["FileType_Media"]) { Patterns = [.. FileTypes.VideoExtensions.Concat(FileTypes.AudioExtensions).Select(e => "*" + e)] },
                new FilePickerFileType(loc["FileType_Images"]) { Patterns = [.. FileTypes.RasterExtensions.Select(e => "*" + e)] },
                FilePickerFileTypes.All,
            ],
        });
        FocusCanvas();
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    public async Task<IReadOnlyList<string>> PickPicturesAsync()
    {
        var loc = Localizer.Instance;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = loc["Cmd_AddPicture"].TrimEnd('…'),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(loc["FileType_Images"]) { Patterns = [.. FileTypes.RasterExtensions.Concat(FileTypes.VectorExtensions).Select(e => "*" + e)] }],
        });
        FocusCanvas();
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    public Task CopyAsync(ClipboardContent content) => _clipboard.SetAsync(content);

    public Task<ClipboardContent?> PasteAsync() => _clipboard.GetAsync();

    public async Task<string?> PickReplacementFileAsync(string missingName)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.Instance.Format("Relink_PickTitle", missingName),
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickSavePathAsync(string suggestedName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localizer.Instance["Cmd_SaveAs"].TrimEnd('…'),
            SuggestedFileName = suggestedName,
            DefaultExtension = ProjectFormat.Extension.TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(Localizer.Instance["FileType_Project"]) { Patterns = ["*" + ProjectFormat.Extension] }],
        });
        return file?.TryGetLocalPath();
    }

    public async Task<SaveChangesChoice> AskSaveChangesAsync(string documentTitle)
    {
        var loc = Localizer.Instance;
        var result = await MessageWindow.ShowAsync(
            owner,
            loc["Dialog_SaveChangesTitle"],
            loc.Format("Dialog_SaveChangesMessage", documentTitle),
            [
                (loc["Dialog_Save"], loc["Tip_DialogSave"], SaveChangesChoice.Save, true),
                (loc["Dialog_DontSave"], loc["Tip_DialogDontSave"], SaveChangesChoice.DontSave, false),
                (loc["Common_Cancel"], loc["Tip_DialogKeep"], SaveChangesChoice.Cancel, false),
            ],
            SaveChangesChoice.Cancel);
        return result;
    }

    public Task<bool> AskStopExportAsync(string documentTitle)
    {
        var loc = Localizer.Instance;
        return MessageWindow.ShowAsync(
            owner,
            loc["Dialog_StopExportTitle"],
            loc.Format("Dialog_StopExportMessage", documentTitle),
            [
                (loc["Dialog_KeepExporting"], loc["Tip_DialogKeepExporting"], false, true),
                (loc["Dialog_StopExport"], loc["Tip_DialogStopExport"], true, false),
            ],
            false);
    }

    public async Task<bool> OpenWithSystemAsync(string path) =>
        Directory.Exists(path) ? await owner.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path))
            : File.Exists(path) && await owner.Launcher.LaunchFileInfoAsync(new FileInfo(path));

    public async Task<bool> ConfirmAsync(string title, string message, string action, string actionTip)
    {
        var loc = Localizer.Instance;
        var confirmed = await MessageWindow.ShowAsync(owner, title, message, [(loc["Common_Cancel"], loc["Tip_Cancel"], false, true), (action, actionTip, true, false)], false);
        FocusCanvas();
        return confirmed;
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        await MessageWindow.ShowAsync(owner, title, message);
        FocusCanvas();
    }

    public async Task<Document?> AskNewDocumentAsync(DocumentKind kind)
    {
        var viewModel = new NewDocumentViewModel(kind);
        var window = new NewDocumentWindow { DataContext = viewModel };
        Document? result = null;
        viewModel.CloseRequested += (_, document) =>
        {
            result = document;
            window.Close();
        };
        await window.ShowDialog(owner);
        FocusCanvas();
        return result;
    }

    public async Task ShowSettingsAsync(SettingsViewModel settings)
    {
        var window = new SettingsWindow { DataContext = settings };
        settings.CloseRequested += (_, _) => window.Close();
        var loading = settings.LoadAudioDevicesAsync();
        await window.ShowDialog(owner);
        FocusCanvas();
        await loading;
    }

    public async Task<TResult?> ShowDialogAsync<TResult>(DialogViewModel<TResult> viewModel)
        where TResult : class
    {
        Window window = viewModel switch
        {
            ResizeViewModel => new ResizeWindow(),
            CanvasSizeViewModel => new CanvasSizeWindow(),
            ExportImageViewModel => new ExportImageWindow(),
            AdjustmentViewModel => new AdjustmentWindow(),
            LayerEffectsViewModel => new LayerEffectsWindow(),
            TextToolViewModel => new TextToolWindow(),
            VectorExportViewModel => new VectorExportWindow(),
            RelinkViewModel => new RelinkWindow(),
            ExportVideoViewModel => new ExportVideoWindow(),
            _ => throw new NotSupportedException(viewModel.GetType().Name),
        };
        window.DataContext = viewModel;
        TResult? result = null;
        viewModel.CloseRequested += (_, value) =>
        {
            result = value;
            window.Close();
        };
        if (window is AdjustmentWindow or LayerEffectsWindow)
        {
            PlaceAside(window);
        }

        await window.ShowDialog(owner);
        FocusCanvas();
        return result;
    }

    /// <summary>To the right, over the panels: what these windows change has to be seen.</summary>
    private void PlaceAside(Window window)
    {
        const int Margin = 16;
        const int BelowBars = 120;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = owner.PointToScreen(new Point(Math.Max(Margin, owner.ClientSize.Width - window.Width - Margin), BelowBars));
    }

    public async Task<string?> PickExportPathAsync(string suggestedName, Imaging.ExportFormat format)
    {
        var extension = Imaging.ImageFormats.Extension(format);
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localizer.Instance["Cmd_Export"].TrimEnd('…'),
            SuggestedFileName = suggestedName + extension,
            DefaultExtension = extension.TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(Localizer.Instance["Export_Format" + format]) { Patterns = ["*" + extension] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return null;
        }

        return Path.HasExtension(path) ? path : path + extension;
    }

    public async Task<string?> PickSaveFileAsync(string suggestedName, string extension, string typeLabel)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localizer.Instance["Cmd_Export"].TrimEnd('…'),
            SuggestedFileName = suggestedName + extension,
            DefaultExtension = extension.TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(typeLabel) { Patterns = ["*" + extension] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return null;
        }

        return Path.HasExtension(path) ? path : path + extension;
    }

    public async Task ShowShortcutsAsync()
    {
        await new ShortcutsWindow { DataContext = new ShortcutsViewModel() }.ShowDialog(owner);
        FocusCanvas();
    }

    public async Task<IReadOnlyList<RecoverableDocument>?> AskRecoveryAsync(IReadOnlyList<RecoverableDocument> documents)
    {
        var viewModel = new RecoveryViewModel(documents);
        var window = new RecoveryWindow { DataContext = viewModel };
        IReadOnlyList<RecoverableDocument>? result = null;
        viewModel.CloseRequested += (_, chosen) =>
        {
            result = chosen;
            window.Close();
        };
        await window.ShowDialog(owner);
        FocusCanvas();
        return result;
    }
}
