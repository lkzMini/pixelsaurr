using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Tests;

public class LayerTreeTests
{
    private static readonly RasterLayer Sky = Layer("Sky"), Hill = Layer("Hill"), Tree = Layer("Tree"), Text = Layer("Text");
    private static readonly RasterFolder Land = new("Land"), Plants = new("Plants");

    /// <summary>Bottom to top: Sky, Land (Hill, Plants (Tree)), Text.</summary>
    private static readonly IReadOnlyList<LayerNode> All =
        [new(Sky), new(Land, [new LayerNode(Hill), new LayerNode(Plants, [new LayerNode(Tree)])]), new(Text)];

    private static RasterLayer Layer(string name) => new(name, new PixelBuffer(1, 1));

    private static string Show(IReadOnlyList<LayerNode>? tree) =>
        tree is null ? "nothing" : string.Join(" ", tree.Select(n => n.IsFolder ? $"{n.Item.Name}({Show(n.Children)})" : n.Item.Name));

    [Fact]
    public void Layers_are_listed_from_the_bottom_and_know_their_folders()
    {
        Assert.Equal([Sky, Hill, Tree, Text], All.Layers());
        Assert.Equal([Land, Plants], All.FoldersOf(Tree));
        Assert.Empty(All.FoldersOf(Sky));
        Assert.Equal([Hill, Plants], All.SiblingsOf(Plants).Select(n => n.Item));
    }

    [Fact]
    public void Things_go_above_below_and_inside_others()
    {
        Assert.Equal("Land(Hill Plants(Tree)) Sky Text", Show(All.Move([Sky], Land, DropPlace.Above)));
        Assert.Equal("Sky Land(Hill Text Plants(Tree))", Show(All.Move([Text], Plants, DropPlace.Below)));
        Assert.Equal("Sky Land(Hill Plants(Tree Text))", Show(All.Move([Text], Plants, DropPlace.Inside)));
        Assert.Equal("Sky Land(Hill) Plants(Tree) Text", Show(All.Move([Plants, Tree], Land, DropPlace.Above)));
        Assert.Equal("Land(Hill Plants(Tree Sky Text))", Show(All.Move([Text, Sky], Plants, DropPlace.Inside)));
    }

    [Fact]
    public void A_folder_does_not_go_into_itself_and_staying_is_not_a_move()
    {
        Assert.Null(All.Move([Land], Tree, DropPlace.Above));
        Assert.Null(All.Move([Land], Land, DropPlace.Inside));
        Assert.Null(All.Move([Sky], Text, DropPlace.Inside));
        Assert.Null(All.Move([Sky], Land, DropPlace.Below));
    }

    [Fact]
    public void Grouping_takes_the_place_of_the_topmost_and_ungrouping_undoes_it()
    {
        var folder = new RasterFolder("New");
        Assert.Equal("Land(Plants(Tree)) New(Sky Hill Text)", Show(All.Group([Text, Sky, Hill], folder)));
        Assert.Equal("Sky Land(New(Hill Plants(Tree))) Text", Show(All.Group([Hill, Plants], folder)));
        Assert.True(All.Group([Land], folder).Ungroup(folder).SameAs(All));
        Assert.Equal("Sky Hill Plants(Tree) Text", Show(All.Ungroup(Land)));
    }

    [Fact]
    public void A_lock_or_an_eye_reaches_what_is_inside()
    {
        var (inner, outer, layer, other) = (new RasterFolder("Inner"), new RasterFolder("Outer"), Layer("In"), Layer("Beside"));
        IReadOnlyList<LayerNode> tree = [new(outer, [new LayerNode(other), new LayerNode(inner, [new LayerNode(layer)])])];

        inner.IsLocked = true;
        Assert.Equal(inner, tree.LockOn(layer));
        Assert.Equal(inner, tree.LockOn(outer));
        Assert.Null(tree.LockOn(other));

        outer.IsVisible = false;
        Assert.False(tree.IsShown(layer));
    }
}
