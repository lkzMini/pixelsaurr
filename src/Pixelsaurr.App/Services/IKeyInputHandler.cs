using Avalonia.Input;

namespace Pixelsaurr.App.Services;

/// <summary>An editor that wants plain keys (Space, J/K/L, S…) wherever the focus is in the window, unless a text field has it.</summary>
public interface IKeyInputHandler
{
    void KeyDown(KeyEventArgs e);
}
