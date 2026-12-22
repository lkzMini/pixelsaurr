using Pixelsaurr.App.Services;

namespace Pixelsaurr.App.Tests;

public class SelfCheckTests
{
    [Fact]
    public async Task Everything_that_ships_with_the_app_works()
    {
        using var report = new StringWriter();

        var result = await SelfCheck.RunAsync(report);

        Assert.True(result == 0, report.ToString());
        Assert.Contains("Export Mp4", report.ToString(), StringComparison.Ordinal);
    }
}
