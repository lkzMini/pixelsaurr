using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace Lienzo.App.Services;

/// <summary>Decides whether a key typed somewhere in the window may act as a tool key or plain-key shortcut.</summary>
public static class KeyRouting
{
    /// <summary>True when the element, or any of its ancestors, is a control that accepts typed text.</summary>
    public static bool IsEditable(object? element)
    {
        for (var current = element as StyledElement; current is not null; current = Parent(current))
        {
            switch (current)
            {
                case TextBox { IsReadOnly: false }:
                case NumericUpDown:
                case AutoCompleteBox:
                case ComboBox { IsEditable: true }:
                case MaskedTextBox:
                    return true;
            }
        }

        return false;
    }

    /// <summary>A gesture without Ctrl, Alt or Meta is something a user could be typing.</summary>
    public static bool IsPlainKey(KeyModifiers modifiers) =>
        (modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0;

    public static bool ShouldForwardToTool(object? source, KeyModifiers modifiers) =>
        !(IsPlainKey(modifiers) && IsEditable(source));

    /// <summary>Wraps a plain-key shortcut so it does nothing while the focused element accepts text.</summary>
    public static ICommand GuardPlainKey(ICommand command, Func<object?> focused) => new GuardedCommand(command, focused);

    private static StyledElement? Parent(StyledElement element) =>
        (element as Visual)?.GetVisualParent() as StyledElement ?? (element as ILogical)?.GetLogicalParent() as StyledElement;

    private sealed class GuardedCommand(ICommand inner, Func<object?> focused) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add => inner.CanExecuteChanged += value;
            remove => inner.CanExecuteChanged -= value;
        }

        public bool CanExecute(object? parameter) => !IsEditable(focused()) && inner.CanExecute(parameter);

        public void Execute(object? parameter)
        {
            if (CanExecute(parameter))
            {
                inner.Execute(parameter);
            }
        }
    }
}
