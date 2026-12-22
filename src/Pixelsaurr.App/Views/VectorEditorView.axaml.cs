using Avalonia.Controls;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.ViewModels;

namespace Pixelsaurr.App.Views;

/// <summary>Keeps the objects list and the document selection in step, in both directions.</summary>
public partial class VectorEditorView : UserControl
{
    private VectorDocumentViewModel? _viewModel;
    private const double NarrowBelow = 1000;

    private bool _syncing;

    public VectorEditorView()
    {
        InitializeComponent();
        PanelMemory.Attach(this, Panels, (Panels.ColumnDefinitions[3], "illustration.right"));
        PanelMemory.Attach(this, SidePanel, (SidePanel.RowDefinitions[2], "illustration.objects"));
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < NarrowBelow);
        ObjectTree.SelectionChanged += OnTreeSelectionChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.SelectionChanged -= OnDocumentSelectionChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as VectorDocumentViewModel;
        if (_viewModel is not null)
        {
            _viewModel.SelectionChanged += OnDocumentSelectionChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            OnDocumentSelectionChanged(this, EventArgs.Empty);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VectorDocumentViewModel.Rows))
        {
            OnDocumentSelectionChanged(this, EventArgs.Empty);
        }
    }

    private void OnTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _viewModel is null)
        {
            return;
        }

        _syncing = true;
        try
        {
            _viewModel.SelectFromTree(ObjectTree.SelectedItems?.OfType<VectorNodeItem>().ToList() ?? []);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnDocumentSelectionChanged(object? sender, EventArgs e)
    {
        if (_syncing || _viewModel is null)
        {
            return;
        }

        _syncing = true;
        try
        {
            ObjectTree.SelectedItems?.Clear();
            var showing = _viewModel.Rows.ToHashSet();
            foreach (var node in _viewModel.Selection.Take(500))
            {
                if (_viewModel.ItemFor(node) is { } item && showing.Contains(item))
                {
                    ObjectTree.SelectedItems?.Add(item);
                }
            }

            if (ObjectTree.SelectedItems is { Count: > 0 } selected)
            {
                ObjectTree.ScrollIntoView(selected[0]!);
            }
        }
        finally
        {
            _syncing = false;
        }
    }
}
