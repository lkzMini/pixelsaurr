using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace Pixelsaurr.App.Services;

/// <summary>Decides whether a key typed somewhere in the window may act as a tool key or plain-key shortcut.</summary>
public static class KeyRouting
{
    /// <summary>True when the element, or any of its ancestors, is a control that accepts typed text.</summary>
    /// <remarks>
    /// The visual and logical chains are walked separately: mixing them (visual parent, else logical parent)
    /// can loop forever through popups and templated parts.
    /// </remarks>
    public static bool IsEditable(object? element) =>
        (element as Visual)?.GetSelfAndVisualAncestors().Any(IsEditableControl) == true
        || (element as ILogical)?.GetSelfAndLogicalAncestors().Any(IsEditableControl) == true;

    private static bool IsEditableControl(object control) => control switch
    {
        TextBox { IsReadOnly: false } => true,
        NumericUpDown or AutoCompleteBox or ComboBox { IsEditable: true } => true,
        _ => false,
    };

    /// <summary>A gesture without Ctrl, Alt or Meta is something a user could be typing.</summary>
    public static bool IsPlainKey(KeyModifiers modifiers) =>
        (modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0;

    public static bool ShouldForwardToTool(object? source, KeyModifiers modifiers) =>
        !(IsPlainKey(modifiers) && IsEditable(source));

    /// <summary>
    /// Window shortcuts that a text field needs for itself: plain keys (typing, Delete) and the editing gestures
    /// Ctrl+A, Ctrl+C, Ctrl+V, Ctrl+X, Ctrl+Z and Ctrl+Y. Window key bindings run before the focused field sees the key.
    /// </summary>
    public static bool BelongsToTextFields(KeyGesture gesture) =>
        IsPlainKey(gesture.KeyModifiers)
        || ((gesture.KeyModifiers & ~KeyModifiers.Shift) == KeyModifiers.Control && gesture.Key is Key.A or Key.C or Key.V or Key.X or Key.Z or Key.Y);

    /// <summary>Wraps a shortcut so it does nothing (and leaves the key to the field) while the focused element accepts text.</summary>
    public static ICommand GuardForTextFields(ICommand command, Func<object?> focused) => new GuardedCommand(command, focused);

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
