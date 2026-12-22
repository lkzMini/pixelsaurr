using System.Collections.ObjectModel;
using Pixelsaurr.Core.Commands;

namespace Pixelsaurr.Core.Tests;

public class UndoHistoryTests
{
    private sealed class Counter
    {
        public int Value { get; set; }
    }

    private sealed class AddCommand(Counter counter, int amount, long bytes = 0) : IUndoableCommand, IDisposable
    {
        public bool Disposed { get; private set; }

        public string Description => $"add {amount}";

        public long EstimatedBytes => bytes;

        public void Execute() => counter.Value += amount;

        public void Undo() => counter.Value -= amount;

        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void Execute_undo_redo_round_trip()
    {
        var counter = new Counter();
        var history = new UndoHistory();

        history.Execute(new AddCommand(counter, 2));
        history.Execute(new AddCommand(counter, 3));
        Assert.Equal(5, counter.Value);

        history.Undo();
        Assert.Equal(2, counter.Value);
        Assert.True(history.CanRedo);
        Assert.Equal("add 3", history.RedoDescription);

        history.Redo();
        Assert.Equal(5, counter.Value);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void New_command_discards_redo_and_disposes_it()
    {
        var counter = new Counter();
        var history = new UndoHistory();
        var undone = new AddCommand(counter, 1);
        history.Execute(undone);
        history.Undo();

        history.Execute(new AddCommand(counter, 5));

        Assert.False(history.CanRedo);
        Assert.True(undone.Disposed);
        Assert.Equal(5, counter.Value);
    }

    [Fact]
    public void Step_limit_drops_oldest_commands()
    {
        var counter = new Counter();
        var history = new UndoHistory(maxSteps: 3);
        var first = new AddCommand(counter, 1);
        history.Execute(first);
        for (var i = 0; i < 4; i++)
        {
            history.Execute(new AddCommand(counter, 1));
        }

        Assert.Equal(3, history.UndoCount);
        Assert.True(first.Disposed);
        while (history.CanUndo)
        {
            history.Undo();
        }

        Assert.Equal(2, counter.Value);
    }

    [Fact]
    public void Memory_limit_drops_oldest_but_keeps_latest_even_if_too_big()
    {
        var counter = new Counter();
        var history = new UndoHistory(maxSteps: 100, maxBytes: 1000);
        history.Execute(new AddCommand(counter, 1, bytes: 400));
        history.Execute(new AddCommand(counter, 1, bytes: 400));
        history.Execute(new AddCommand(counter, 1, bytes: 400));

        Assert.Equal(2, history.UndoCount);
        Assert.Equal(800, history.TotalBytes);

        history.Execute(new AddCommand(counter, 1, bytes: 5000));

        Assert.Equal(1, history.UndoCount);
        Assert.Equal(5000, history.TotalBytes);
    }

    [Fact]
    public void Lowering_limits_trims_immediately()
    {
        var counter = new Counter();
        var history = new UndoHistory();
        for (var i = 0; i < 10; i++)
        {
            history.Execute(new AddCommand(counter, 1));
        }

        history.SetLimits(maxSteps: 4, maxBytes: UndoHistory.DefaultMaxBytes);

        Assert.Equal(4, history.UndoCount);
    }

    [Fact]
    public void Dirty_tracks_the_save_point_through_undo_and_redo()
    {
        var counter = new Counter();
        var history = new UndoHistory();
        Assert.False(history.IsDirty);

        history.Execute(new AddCommand(counter, 1));
        Assert.True(history.IsDirty);

        history.MarkSaved();
        Assert.False(history.IsDirty);

        history.Execute(new AddCommand(counter, 1));
        Assert.True(history.IsDirty);

        history.Undo();
        Assert.False(history.IsDirty);

        history.Undo();
        Assert.True(history.IsDirty);

        history.Redo();
        Assert.False(history.IsDirty);
    }

    [Fact]
    public void Save_point_lost_in_discarded_redo_stays_dirty()
    {
        var counter = new Counter();
        var history = new UndoHistory();
        history.Execute(new AddCommand(counter, 1));
        history.MarkSaved();
        history.Undo();

        history.Execute(new AddCommand(counter, 2));

        Assert.True(history.IsDirty);
    }

    [Fact]
    public void Property_changes_merge_into_one_step()
    {
        var target = new Counter();
        var history = new UndoHistory();

        foreach (var value in new[] { 10, 20, 30 })
        {
            history.Execute(new SetPropertyCommand<int>(target, nameof(Counter.Value), v => target.Value = v, target.Value, value, "value"));
        }

        Assert.Equal(1, history.UndoCount);
        history.Undo();
        Assert.Equal(0, target.Value);
        history.Redo();
        Assert.Equal(30, target.Value);
    }

    [Fact]
    public void Property_change_does_not_merge_across_save_point()
    {
        var target = new Counter();
        var history = new UndoHistory();
        history.Execute(new SetPropertyCommand<int>(target, "Value", v => target.Value = v, 0, 10, "value"));
        history.MarkSaved();

        history.Execute(new SetPropertyCommand<int>(target, "Value", v => target.Value = v, 10, 20, "value"));

        Assert.Equal(2, history.UndoCount);
        history.Undo();
        Assert.False(history.IsDirty);
        Assert.Equal(10, target.Value);
    }

    [Fact]
    public void Collection_commands_insert_remove_and_move()
    {
        var items = new ObservableCollection<string> { "a", "b", "c" };
        var history = new UndoHistory();

        history.Execute(new InsertItemCommand<string>(items, 1, "x", "insert"));
        history.Execute(new RemoveItemCommand<string>(items, 3, "remove"));
        history.Execute(new MoveItemCommand<string>(items, 0, 2, "move"));
        Assert.Equal(["x", "b", "a"], items);

        history.Undo();
        history.Undo();
        history.Undo();
        Assert.Equal(["a", "b", "c"], items);
    }

    [Fact]
    public void Composite_undoes_in_reverse_order()
    {
        var items = new ObservableCollection<string>();
        var history = new UndoHistory();

        history.Execute(new CompositeCommand("two", [
            new InsertItemCommand<string>(items, 0, "a", "a"),
            new InsertItemCommand<string>(items, 1, "b", "b"),
        ]));
        Assert.Equal(["a", "b"], items);

        history.Undo();
        Assert.Empty(items);
        Assert.Equal(1, history.RedoCount);
    }

    [Fact]
    public void Version_changes_on_every_operation()
    {
        var counter = new Counter();
        var history = new UndoHistory();
        var versions = new HashSet<long> { history.Version };

        history.Execute(new AddCommand(counter, 1));
        versions.Add(history.Version);
        history.Undo();
        versions.Add(history.Version);
        history.Redo();
        versions.Add(history.Version);

        Assert.Equal(4, versions.Count);
    }

    [Fact]
    public void A_slider_moved_while_saving_keeps_the_document_dirty()
    {
        var target = new Counter();
        var history = new UndoHistory();
        history.Execute(new SetPropertyCommand<int>(target, "Value", v => target.Value = v, 0, 10, "value"));

        var savePoint = history.CaptureSavePoint();
        history.Execute(new SetPropertyCommand<int>(target, "Value", v => target.Value = v, 10, 20, "value"));
        history.MarkSaved(savePoint);

        Assert.Equal(1, history.UndoCount);
        Assert.True(history.IsDirty);
    }

    [Fact]
    public void Undoing_everything_that_is_left_does_not_pass_for_saved_when_older_steps_were_dropped()
    {
        var counter = new Counter();
        var history = new UndoHistory(maxSteps: 2);
        for (var i = 0; i < 4; i++)
        {
            history.Execute(new AddCommand(counter, 1));
        }

        history.Undo();
        history.Undo();

        Assert.Equal(2, counter.Value);
        Assert.True(history.IsDirty);
    }

    [Fact]
    public void Clearing_the_history_keeps_what_is_saved()
    {
        var counter = new Counter();
        var history = new UndoHistory();
        history.Execute(new AddCommand(counter, 1));
        history.MarkSaved();

        history.Clear();
        Assert.False(history.IsDirty);

        history.Execute(new AddCommand(counter, 1));
        history.Clear();
        Assert.True(history.IsDirty);
    }

    [Fact]
    public void Edit_during_background_save_keeps_document_dirty()
    {
        var counter = new Counter();
        var history = new UndoHistory();
        history.Execute(new AddCommand(counter, 1));

        var savePoint = history.CaptureSavePoint();
        history.Execute(new AddCommand(counter, 1));
        history.MarkSaved(savePoint);

        Assert.True(history.IsDirty);
        history.Undo();
        Assert.False(history.IsDirty);
    }
}
