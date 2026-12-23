using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Pixelsaurr.App.Controls;
using Pixelsaurr.App.ViewModels;

namespace Pixelsaurr.App.Views;

public partial class RasterEditorView : UserControl
{
    private const double NarrowBelow = 900;

    /// <summary>Below this height the tools do not fit in one column.</summary>
    private const double LowBelow = 850;

    /// <summary>Below this height the list of goals would leave no room for the layers.</summary>
    private const double ShortBelow = 600;

    /// <summary>What the rest of the view takes of its height, with room for a few layers.</summary>
    private const double BesideGoals = 530;

    private const double LeastGoals = 84;

    private readonly LayerListInput _layers;
    private RasterDocumentViewModel? _image;

    public RasterEditorView()
    {
        InitializeComponent();
        _layers = new LayerListInput(LayerList, Rename);
        LayerName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                LayerList.Focus();
                e.Handled = true;
            }
        };
        PanelMemory.Attach(this, Panels, (Panels.ColumnDefinitions[3], "image.right"));
        SizeChanged += (_, e) =>
        {
            Classes.Set("narrow", e.NewSize.Width < NarrowBelow);
            Classes.Set("low", e.NewSize.Height < LowBelow);
            if (DataContext is RasterDocumentViewModel image && e.NewSize.Height < ShortBelow != e.PreviousSize.Height < ShortBelow)
            {
                image.ShowGoals = e.NewSize.Height >= ShortBelow;
            }

            FitGoals();
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _image?.PropertyChanged -= OnImageChanged;
        _image = DataContext as RasterDocumentViewModel;
        _image?.PropertyChanged += OnImageChanged;
        _layers.Attach(_image);
        FitGoals();
    }

    private void OnImageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RasterDocumentViewModel.HasScope))
        {
            FitGoals();
        }
    }

    /// <summary>With several layers their list matters more: the goals scroll when there is not room for both.</summary>
    private void FitGoals() => Goals.MaxHeight = _image is { HasScope: true } ? Math.Max(LeastGoals, Bounds.Height - BesideGoals) : double.PositiveInfinity;

    private void OnRename(object? sender, RoutedEventArgs e) => Rename();

    private void Rename()
    {
        LayerName.Focus();
        LayerName.SelectAll();
    }
}
