using Avalonia.Controls;
using Lienzo.App.ViewModels;

namespace Lienzo.App.Views;

/// <summary>Keeps the objects tree and the document selection in step, in both directions.</summary>
public partial class VectorEditorView : UserControl
{
    private VectorDocumentViewModel? _viewModel;
    private bool _syncing;

    public VectorEditorView()
    {
        InitializeComponent();
        ObjectTree.SelectionChanged += OnTreeSelectionChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.SelectionChanged -= OnDocumentSelectionChanged;
        }

        _viewModel = DataContext as VectorDocumentViewModel;
        if (_viewModel is not null)
        {
            _viewModel.SelectionChanged += OnDocumentSelectionChanged;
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
            _viewModel.SelectFromTree(ObjectTree.SelectedItems.OfType<VectorNodeItem>().ToList());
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
            ObjectTree.SelectedItems.Clear();
            foreach (var node in _viewModel.Selection.Take(500))
            {
                if (_viewModel.ItemFor(node) is { } item)
                {
                    ObjectTree.SelectedItems.Add(item);
                }
            }
        }
        finally
        {
            _syncing = false;
        }
    }
}
