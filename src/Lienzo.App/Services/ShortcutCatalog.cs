using Avalonia.Input;

namespace Lienzo.App.Services;

public enum ShortcutCommand
{
    NewImage,
    NewIllustration,
    NewVideo,
    Open,
    Save,
    SaveAs,
    CloseTab,
    Exit,
    Undo,
    Redo,
    Settings,
    NextTab,
    PreviousTab,
    Shortcuts,
}

public sealed record Shortcut(ShortcutCommand Command, KeyGesture Gesture, string DescriptionKey, string GroupKey);

/// <summary>Single source for the key bindings and the shortcuts panel, so they cannot drift apart.</summary>
public static class ShortcutCatalog
{
    private const string File = "Shortcuts_GroupFile";
    private const string Edit = "Shortcuts_GroupEdit";
    private const string Window = "Shortcuts_GroupWindow";

    public static IReadOnlyList<Shortcut> All { get; } =
    [
        new(ShortcutCommand.NewImage, KeyGesture.Parse("Ctrl+N"), "Cmd_NewImage", File),
        new(ShortcutCommand.NewIllustration, KeyGesture.Parse("Ctrl+Shift+N"), "Cmd_NewIllustration", File),
        new(ShortcutCommand.NewVideo, KeyGesture.Parse("Ctrl+Alt+N"), "Cmd_NewVideo", File),
        new(ShortcutCommand.Open, KeyGesture.Parse("Ctrl+O"), "Cmd_Open", File),
        new(ShortcutCommand.Save, KeyGesture.Parse("Ctrl+S"), "Cmd_Save", File),
        new(ShortcutCommand.SaveAs, KeyGesture.Parse("Ctrl+Shift+S"), "Cmd_SaveAs", File),
        new(ShortcutCommand.CloseTab, KeyGesture.Parse("Ctrl+W"), "Cmd_CloseTab", File),
        new(ShortcutCommand.Exit, KeyGesture.Parse("Ctrl+Q"), "Cmd_Exit", File),
        new(ShortcutCommand.Undo, KeyGesture.Parse("Ctrl+Z"), "Cmd_Undo", Edit),
        new(ShortcutCommand.Redo, KeyGesture.Parse("Ctrl+Y"), "Cmd_Redo", Edit),
        new(ShortcutCommand.Redo, KeyGesture.Parse("Ctrl+Shift+Z"), "Cmd_Redo", Edit),
        new(ShortcutCommand.Settings, KeyGesture.Parse("Ctrl+OemComma"), "Cmd_Settings", Edit),
        new(ShortcutCommand.NextTab, KeyGesture.Parse("Ctrl+PageDown"), "Cmd_NextTab", Window),
        new(ShortcutCommand.PreviousTab, KeyGesture.Parse("Ctrl+PageUp"), "Cmd_PreviousTab", Window),
        new(ShortcutCommand.Shortcuts, KeyGesture.Parse("F1"), "Cmd_Shortcuts", Window),
    ];

    public static KeyGesture? GestureFor(ShortcutCommand command) =>
        All.FirstOrDefault(s => s.Command == command)?.Gesture;
}
