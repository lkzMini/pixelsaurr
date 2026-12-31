using Avalonia.Input;

namespace Pixelsaurr.App.Services;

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
    Export,
    ZoomIn,
    ZoomOut,
    FitToScreen,
    ActualSize,
    ToggleRulers,
    DuplicateLayer,
    MergeDown,
    ResizeImage,
    CanvasSize,
    SelectAll,
    Deselect,
    InvertSelection,
    ClearSelection,
    Group,
    Ungroup,
    BringForward,
    SendBackward,
    BringToFront,
    SendToBack,
    ImportMedia,
    AddPicture,
    Cut,
    Copy,
    Paste,
}

public sealed record Shortcut(ShortcutCommand Command, KeyGesture Gesture, string DescriptionKey, string GroupKey);

/// <summary>A key handled by the image canvas itself while it has focus (not a window key binding).</summary>
public sealed record CanvasKey(string Keys, string DescriptionKey);

/// <summary>Single source for the key bindings and the shortcuts panel, so they cannot drift apart.</summary>
public static class ShortcutCatalog
{
    private const string File = "Shortcuts_GroupFile";
    private const string Edit = "Shortcuts_GroupEdit";
    private const string Window = "Shortcuts_GroupWindow";
    private const string Image = "Shortcuts_GroupImage";
    private const string Illustration = "Shortcuts_GroupIllustration";
    private const string Video = "Shortcuts_GroupVideo";

    public static IReadOnlyList<Shortcut> All { get; } =
    [
        new(ShortcutCommand.NewImage, KeyGesture.Parse("Ctrl+N"), "Cmd_NewImage", File),
        new(ShortcutCommand.NewIllustration, KeyGesture.Parse("Ctrl+Shift+N"), "Cmd_NewIllustration", File),
        new(ShortcutCommand.NewVideo, KeyGesture.Parse("Ctrl+Alt+N"), "Cmd_NewVideo", File),
        new(ShortcutCommand.Open, KeyGesture.Parse("Ctrl+O"), "Cmd_Open", File),
        new(ShortcutCommand.Save, KeyGesture.Parse("Ctrl+S"), "Cmd_Save", File),
        new(ShortcutCommand.SaveAs, KeyGesture.Parse("Ctrl+Shift+S"), "Cmd_SaveAs", File),
        new(ShortcutCommand.Export, KeyGesture.Parse("Ctrl+Shift+E"), "Cmd_Export", File),
        new(ShortcutCommand.CloseTab, KeyGesture.Parse("Ctrl+W"), "Cmd_CloseTab", File),
        new(ShortcutCommand.Exit, KeyGesture.Parse("Ctrl+Q"), "Cmd_Exit", File),
        new(ShortcutCommand.Undo, KeyGesture.Parse("Ctrl+Z"), "Cmd_Undo", Edit),
        new(ShortcutCommand.Redo, KeyGesture.Parse("Ctrl+Y"), "Cmd_Redo", Edit),
        new(ShortcutCommand.Redo, KeyGesture.Parse("Ctrl+Shift+Z"), "Cmd_Redo", Edit),
        new(ShortcutCommand.Cut, KeyGesture.Parse("Ctrl+X"), "Cmd_Cut", Edit),
        new(ShortcutCommand.Copy, KeyGesture.Parse("Ctrl+C"), "Cmd_Copy", Edit),
        new(ShortcutCommand.Paste, KeyGesture.Parse("Ctrl+V"), "Cmd_Paste", Edit),
        new(ShortcutCommand.Settings, KeyGesture.Parse("Ctrl+OemComma"), "Cmd_Settings", Edit),
        new(ShortcutCommand.NextTab, KeyGesture.Parse("Ctrl+PageDown"), "Cmd_NextTab", Window),
        new(ShortcutCommand.PreviousTab, KeyGesture.Parse("Ctrl+PageUp"), "Cmd_PreviousTab", Window),
        new(ShortcutCommand.Shortcuts, KeyGesture.Parse("F1"), "Cmd_Shortcuts", Window),
        new(ShortcutCommand.AddPicture, KeyGesture.Parse("Ctrl+I"), "Cmd_AddPicture", Image),
        new(ShortcutCommand.ZoomIn, KeyGesture.Parse("Ctrl+OemPlus"), "Cmd_ZoomIn", Image),
        new(ShortcutCommand.ZoomIn, KeyGesture.Parse("Ctrl+Add"), "Cmd_ZoomIn", Image),
        new(ShortcutCommand.ZoomOut, KeyGesture.Parse("Ctrl+OemMinus"), "Cmd_ZoomOut", Image),
        new(ShortcutCommand.ZoomOut, KeyGesture.Parse("Ctrl+Subtract"), "Cmd_ZoomOut", Image),
        new(ShortcutCommand.FitToScreen, KeyGesture.Parse("Ctrl+D0"), "Cmd_FitToScreen", Image),
        new(ShortcutCommand.ActualSize, KeyGesture.Parse("Ctrl+D1"), "Cmd_ActualSize", Image),
        new(ShortcutCommand.ToggleRulers, KeyGesture.Parse("Ctrl+R"), "Cmd_Rulers", Image),
        new(ShortcutCommand.DuplicateLayer, KeyGesture.Parse("Ctrl+J"), "Cmd_DuplicateLayer", Image),
        new(ShortcutCommand.MergeDown, KeyGesture.Parse("Ctrl+E"), "Cmd_MergeDown", Image),
        new(ShortcutCommand.ResizeImage, KeyGesture.Parse("Ctrl+Alt+I"), "Cmd_ResizeImage", Image),
        new(ShortcutCommand.CanvasSize, KeyGesture.Parse("Ctrl+Alt+C"), "Cmd_CanvasSize", Image),
        new(ShortcutCommand.SelectAll, KeyGesture.Parse("Ctrl+A"), "Cmd_SelectAll", Image),
        new(ShortcutCommand.Deselect, KeyGesture.Parse("Ctrl+D"), "Cmd_Deselect", Image),
        new(ShortcutCommand.InvertSelection, KeyGesture.Parse("Ctrl+Shift+I"), "Cmd_InvertSelection", Image),
        new(ShortcutCommand.ClearSelection, KeyGesture.Parse("Delete"), "Cmd_ClearSelection", Image),
        new(ShortcutCommand.Group, KeyGesture.Parse("Ctrl+G"), "Cmd_Group", Edit),
        new(ShortcutCommand.Ungroup, KeyGesture.Parse("Ctrl+Shift+G"), "Cmd_Ungroup", Edit),
        new(ShortcutCommand.BringForward, KeyGesture.Parse("Ctrl+OemCloseBrackets"), "Cmd_BringForward", Illustration),
        new(ShortcutCommand.SendBackward, KeyGesture.Parse("Ctrl+OemOpenBrackets"), "Cmd_SendBackward", Illustration),
        new(ShortcutCommand.BringToFront, KeyGesture.Parse("Ctrl+Shift+OemCloseBrackets"), "Cmd_BringToFront", Illustration),
        new(ShortcutCommand.SendToBack, KeyGesture.Parse("Ctrl+Shift+OemOpenBrackets"), "Cmd_SendToBack", Illustration),
        new(ShortcutCommand.ImportMedia, KeyGesture.Parse("Ctrl+I"), "Cmd_ImportMedia", Video),
    ];

    /// <summary>Plain keys of the video editor (listed in the shortcuts panel).</summary>
    public static IReadOnlyList<CanvasKey> VideoEditor { get; } =
    [
        new("Space", "Key_VideoPlay"), new("J  /  K  /  L", "Key_VideoJkl"), new("← →", "Key_VideoStep"), new("Shift + ← →", "Key_VideoStep10"),
        new("Home  /  End", "Key_VideoHomeEnd"), new("M", "Key_VideoMarker"), new(",  /  .", "Key_VideoMarkerStep"),
    ];

    /// <summary>Tool keys of the image canvas (listed in the shortcuts panel).</summary>
    public static IReadOnlyList<CanvasKey> ImageCanvas { get; } =
    [
        new("V", "Tool_Move"), new("M", "Tool_RectangleSelect"), new("O", "Tool_EllipseSelect"), new("L", "Tool_Lasso"), new("W", "Tool_Wand"),
        new("B", "Tool_Brush"), new("E", "Tool_Eraser"), new("J", "Tool_Spot"), new("S", "Tool_Clone"), new("H", "Tool_Hide"), new("G", "Tool_Fill"), new("I", "Tool_Eyedropper"),
        new("T", "Tool_Text"), new("C", "Tool_Crop"), new("R", "Tool_Straighten"), new("U", "Tool_Shape"),
        new("[  /  ]", "Key_BrushSize"), new("X", "Cmd_SwapColors"), new("D", "Cmd_ResetColors"),
        new("Shift / Alt", "Key_SelectionModes"), new("Enter  /  Esc", "Key_CropApply"), new("← ↑ → ↓", "Key_Nudge"),
        new("Space", "Key_Pan"),
    ];

    /// <summary>Tool keys of the illustration canvas (listed in the shortcuts panel).</summary>
    public static IReadOnlyList<CanvasKey> VectorCanvas { get; } =
    [
        new("V", "VecTool_Select"), new("A", "VecTool_DirectSelect"), new("M", "VecTool_Rectangle"), new("L", "VecTool_Ellipse"),
        new("U", "VecTool_Line"), new("Y", "VecTool_Polygon"), new("P", "VecTool_Pen"), new("N", "VecTool_Pencil"), new("T", "VecTool_Text"),
        new("Shift", "Key_VecConstrain"), new("Alt", "Key_VecFromCenter"), new("← ↑ → ↓", "Key_Nudge"), new("Esc", "Key_VecEscape"),
        new("Enter", "Key_PenEnter"), new("Space", "Key_Pan"),
    ];

    public static KeyGesture? GestureFor(ShortcutCommand command) =>
        All.FirstOrDefault(s => s.Command == command)?.Gesture;
}
