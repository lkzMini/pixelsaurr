using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Pixelsaurr.App.Tests;

public class LicenseTests
{
    private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    [Fact]
    public void Every_package_that_ships_is_in_the_list_of_licenses()
    {
        var list = File.ReadAllText(Path.Combine(Root(), "packaging", "licenses", "THIRD-PARTY.md"));
        using var assets = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "src", "Pixelsaurr.App", "obj", "project.assets.json")));
        var shipped = assets.RootElement.GetProperty("targets").EnumerateObject().First().Value.EnumerateObject()
            .Where(p => p.Value.GetProperty("type").GetString() == "package")
            .Where(p => HasFiles(p.Value, "runtime") || HasFiles(p.Value, "native") || HasFiles(p.Value, "runtimeTargets"))
            .Select(p => p.Name.Split('/')[0])
            .Where(name => !name.EndsWith(".macOS", StringComparison.Ordinal) && !name.EndsWith(".WebAssembly", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(shipped);
        Assert.All(shipped, name => Assert.Contains(name, list, StringComparison.Ordinal));
    }

    private static bool HasFiles(JsonElement package, string kind) =>
        package.TryGetProperty(kind, out var files) && files.EnumerateObject().Any(f => !f.Name.EndsWith("_._", StringComparison.Ordinal));
}
