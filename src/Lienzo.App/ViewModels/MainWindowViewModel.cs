using CommunityToolkit.Mvvm.ComponentModel;

namespace Lienzo.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    [ObservableProperty]
    public partial string Title { get; set; } = "Lienzo";
}
