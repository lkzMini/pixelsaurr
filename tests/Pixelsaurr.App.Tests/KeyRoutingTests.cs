using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;

namespace Pixelsaurr.App.Tests;

public sealed class KeyRoutingTests
{
    [Fact]
    public void ToolKeysAreNotForwardedFromEditableControls()
    {
        Assert.False(KeyRouting.ShouldForwardToTool(new TextBox(), KeyModifiers.None));
        Assert.False(KeyRouting.ShouldForwardToTool(new NumericUpDown(), KeyModifiers.Shift));
        Assert.False(KeyRouting.ShouldForwardToTool(new ComboBox { IsEditable = true }, KeyModifiers.None));
        Assert.False(KeyRouting.ShouldForwardToTool(new AutoCompleteBox(), KeyModifiers.None));
    }

    [Fact]
    public void ChildOfAnEditableControlIsEditable()
    {
        var inner = new Border();
        var field = new FieldWithPart(inner);
        Assert.Same(field, inner.Parent);
        Assert.True(KeyRouting.IsEditable(inner));
    }

    [Fact]
    public void ToolKeysAreForwardedFromOtherControls()
    {
        Assert.True(KeyRouting.ShouldForwardToTool(new Button(), KeyModifiers.None));
        Assert.True(KeyRouting.ShouldForwardToTool(new ListBox(), KeyModifiers.None));
        Assert.True(KeyRouting.ShouldForwardToTool(new TextBox { IsReadOnly = true }, KeyModifiers.None));
        Assert.True(KeyRouting.ShouldForwardToTool(null, KeyModifiers.None));
    }

    [Fact]
    public void ModifierShortcutsStillWorkInsideTextFields()
    {
        Assert.True(KeyRouting.ShouldForwardToTool(new TextBox(), KeyModifiers.Control));
        Assert.True(KeyRouting.IsPlainKey(KeyModifiers.Shift));
        Assert.False(KeyRouting.IsPlainKey(KeyModifiers.Alt));
    }

    [Fact]
    public void PlainKeyShortcutIsIgnoredWhileTypingInALayerName()
    {
        var runs = 0;
        object? focused = new TextBox();
        ICommand command = KeyRouting.GuardForTextFields(new RelayCommand(() => runs++), () => focused);

        command.Execute(null);
        Assert.Equal(0, runs);

        focused = new Button();
        command.Execute(null);
        Assert.Equal(1, runs);
    }

    [Fact]
    public void Text_editing_gestures_are_left_to_text_fields()
    {
        Assert.True(KeyRouting.BelongsToTextFields(KeyGesture.Parse("Ctrl+A")));
        Assert.True(KeyRouting.BelongsToTextFields(KeyGesture.Parse("Ctrl+Shift+Z")));
        Assert.True(KeyRouting.BelongsToTextFields(KeyGesture.Parse("Delete")));
        Assert.False(KeyRouting.BelongsToTextFields(KeyGesture.Parse("Ctrl+S")));
        Assert.False(KeyRouting.BelongsToTextFields(KeyGesture.Parse("Ctrl+G")));
    }

    private sealed class FieldWithPart : NumericUpDown
    {
        public FieldWithPart(Control part) => LogicalChildren.Add(part);
    }
}
