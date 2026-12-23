using System.Runtime.InteropServices;

namespace Pixelsaurr.Imaging.Tests;

/// <summary>Nothing about the user or the computer is sent anywhere.</summary>
public partial class OnnxTelemetryTests
{
    /// <summary>
    /// Where there is a sender, it is off before the library is loaded. The one for Windows has none: if an update brings
    /// it, it has to be turned off there too.
    /// </summary>
    [Fact]
    public void The_library_cannot_send_anything()
    {
        var name = OperatingSystem.IsWindows() ? "onnxruntime.dll" : "libonnxruntime.so";
        var system = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
        var library = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "runtimes", system, "native", name));
        var hasSender = library.AsSpan().IndexOf("events.data.microsoft.com"u8) >= 0;

        Assert.Equal(OperatingSystem.IsLinux(), hasSender);
        Assert.Equal(hasSender, library.AsSpan().IndexOf("ORT_DISABLE_TELEMETRY"u8) >= 0);
        Assert.True(OnnxTelemetry.TurnOff());
        if (hasSender)
        {
            Assert.Equal("1", Marshal.PtrToStringUTF8(GetVariable(OnnxTelemetry.Variable)));
        }
    }

    [LibraryImport("libc", EntryPoint = "getenv", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial IntPtr GetVariable(string name);
}
