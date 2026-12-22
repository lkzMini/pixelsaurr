using System.Windows.Input;

namespace Pixelsaurr.App.Services;

/// <summary>Key binding target that runs a command of whatever document is active when the key is pressed.</summary>
public sealed class ForwardCommand(Func<ICommand?> target) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => target()?.CanExecute(parameter) == true;

    public void Execute(object? parameter)
    {
        if (target() is { } command && command.CanExecute(parameter))
        {
            command.Execute(parameter);
        }
    }
}
