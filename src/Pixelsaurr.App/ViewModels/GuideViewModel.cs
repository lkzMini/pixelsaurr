using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;

namespace Pixelsaurr.App.ViewModels;

/// <summary>The short guide shown the first time, in a corner of the window: it never blocks the work.</summary>
public sealed partial class GuideViewModel : ObservableObject
{
    private static readonly string[] Steps = ["Welcome", "Start", "Voice", "Help", "Undo", "Again"];

    private readonly AppServices _services;

    public GuideViewModel(AppServices services)
    {
        _services = services;
        IsVisible = !services.Settings.GuideSeen;
        Localizer.Instance.LanguageChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Text), nameof(Progress), nameof(NextText), nameof(IsLast))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial int Index { get; set; }

    public string Title => Localizer.Instance[$"Guide_{Steps[Index]}Title"];

    public string Text => Localizer.Instance[$"Guide_{Steps[Index]}Text"];

    public string Progress => Localizer.Instance.Format("Guide_Progress", Index + 1, Steps.Length);

    public bool IsLast => Index == Steps.Length - 1;

    public string NextText => Localizer.Instance[IsLast ? "Guide_Done" : "Guide_Next"];

    public void Show()
    {
        Index = 0;
        IsVisible = true;
    }

    [RelayCommand]
    private void Next()
    {
        if (IsLast)
        {
            Close();
        }
        else
        {
            Index++;
        }
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back() => Index--;

    private bool CanGoBack() => Index > 0;

    [RelayCommand]
    private void Close()
    {
        IsVisible = false;
        if (!_services.Settings.GuideSeen)
        {
            _services.Settings.GuideSeen = true;
            _services.SaveSettings();
        }
    }
}
