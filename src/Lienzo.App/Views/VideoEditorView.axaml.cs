using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Lienzo.App.ViewModels;

namespace Lienzo.App.Views;

public partial class VideoEditorView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };

    public VideoEditorView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => (DataContext as VideoDocumentViewModel)?.Tick();
        LibraryList.DoubleTapped += OnLibraryDoubleTapped;
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    private void OnLibraryDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is VideoDocumentViewModel viewModel && LibraryList.SelectedItem is MediaItemViewModel item)
        {
            viewModel.AddToTimelineCommand.Execute(item);
        }
    }
}
