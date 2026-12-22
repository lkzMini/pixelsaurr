using Pixelsaurr.Core.Commands;

namespace Pixelsaurr.Core.Tests;

public class MergeTests
{
    private readonly UndoHistory _history = new();
    private readonly object _target = new();
    private int _value;

    private void Set(int value) =>
        _history.Execute(new SetPropertyCommand<int>(_target, "Value", v => _value = v, _value, value, "Set"));

    [Fact]
    public void Changes_merge_until_the_adjustment_ends()
    {
        Set(1);
        Set(2);
        _history.EndMerge();
        Set(3);
        Set(4);

        Assert.Equal(2, _history.UndoCount);
        _history.Undo();
        Assert.Equal(2, _value);
        _history.Undo();
        Assert.Equal(0, _value);
    }

    [Fact]
    public void An_adjustment_that_ends_where_it_started_leaves_no_step()
    {
        Set(5);
        _history.MarkSaved();
        _history.EndMerge();
        Set(8);
        Assert.True(_history.IsDirty);
        Set(5);

        Assert.Equal((1, false), (_history.UndoCount, _history.IsDirty));

        Set(9);
        Assert.Equal((2, true), (_history.UndoCount, _history.IsDirty));
    }

    [Fact]
    public void Coming_back_to_the_start_after_saving_halfway_is_a_change()
    {
        Set(5);
        _history.MarkSaved();
        Set(0);

        Assert.Equal((2, true), (_history.UndoCount, _history.IsDirty));
    }
}
