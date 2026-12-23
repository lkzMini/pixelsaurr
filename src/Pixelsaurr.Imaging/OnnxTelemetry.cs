using System.Runtime.InteropServices;

namespace Pixelsaurr.Imaging;

/// <summary>
/// ONNX Runtime for Linux tells Microsoft that it was started, with a number that identifies the computer, unless this
/// variable is there before it is loaded: its own function to turn it off comes too late (docs/DECISIONS.md D-065).
/// </summary>
public static partial class OnnxTelemetry
{
    internal const string Variable = "ORT_DISABLE_TELEMETRY";

    private static readonly Lazy<bool> Off = new(() => !OperatingSystem.IsLinux() || SetVariable(Variable, "1", 1) == 0);

    /// <summary>To be called when the program starts, as other threads may be reading the variables later; false when it could not.</summary>
    public static bool TurnOff() => Off.Value;

    /// <summary>The one of .NET changes a copy that native libraries do not see.</summary>
    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetVariable(string name, string value, int overwrite);
}
