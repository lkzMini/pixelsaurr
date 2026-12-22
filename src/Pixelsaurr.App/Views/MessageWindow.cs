using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace Pixelsaurr.App.Views;

/// <summary>Modal message box with custom buttons, built in code because it is generic.</summary>
public sealed class MessageWindow : Window
{
    private MessageWindow(string title, string message)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 20,
            Children =
            {
                new SelectableTextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                Buttons,
            },
        };
    }

    private StackPanel Buttons { get; }

    public static Task ShowAsync(Window owner, string title, string message) =>
        ShowAsync(owner, title, message, [(Services.Localizer.Instance["Common_Ok"], Services.Localizer.Instance["Tip_Ok"], true, true)], true);

    public static async Task<T> ShowAsync<T>(Window owner, string title, string message, IReadOnlyList<(string Label, string Tip, T Result, bool IsDefault)> buttons, T dismissResult)
    {
        var window = new MessageWindow(title, message);
        var result = dismissResult;
        foreach (var (label, tip, value, isDefault) in buttons)
        {
            var button = new Button { Content = label, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = isDefault };
            ToolTip.SetTip(button, tip);
            if (isDefault)
            {
                button.Classes.Add("accent");
            }

            button.Click += (_, _) =>
            {
                result = value;
                window.Close();
            };
            window.Buttons.Children.Add(button);
        }

        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                window.Close();
            }
        };
        await window.ShowDialog(owner);
        return result;
    }
}
