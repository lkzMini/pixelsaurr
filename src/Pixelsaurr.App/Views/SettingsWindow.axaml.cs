using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Pixelsaurr.App.ViewModels;

namespace Pixelsaurr.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow() => InitializeComponent();

    private SettingsViewModel? ViewModel => DataContext as SettingsViewModel;

    private async void BrowseFfmpeg(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false });
        if (ViewModel is { } viewModel && files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            viewModel.FfmpegPath = path;
            await viewModel.DetectFfmpegCommand.ExecuteAsync(null);
        }
    }

    private async void BrowseCache(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false });
        if (ViewModel is { } viewModel && folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            viewModel.CacheDirectory = path;
        }
    }
}
