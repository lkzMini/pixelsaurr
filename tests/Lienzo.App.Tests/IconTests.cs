using Lienzo.App.Controls;
using Lienzo.App.ViewModels;

namespace Lienzo.App.Tests;

public sealed class IconTests
{
    [Fact]
    public void Every_tool_has_an_icon() =>
        Assert.All(
            Enum.GetNames<RasterToolKind>().Concat(Enum.GetNames<VectorToolKind>()),
            name => Assert.NotNull(IconData.Find(name)));
}
