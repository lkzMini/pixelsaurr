using System.Runtime.InteropServices;

namespace Pixelsaurr.Media.Audio;

/// <summary>
/// Loads the OpenAL library: the system's, or the one that ships with the app when there is none. Silk.NET looks for it
/// by name and finds the one loaded here; device lists and capture, which it does not expose, are called directly.
/// </summary>
internal static class OpenAlLibrary
{
    private static readonly string[] Names = OperatingSystem.IsWindows()
        ? ["soft_oal.dll", "OpenAL32.dll"]
        : OperatingSystem.IsMacOS()
            ? ["libopenal.1.dylib", "libopenal.dylib"]
            : ["libopenal.so.1", "libopenal.so", Path.Combine(AppContext.BaseDirectory, "openal", "libopenal.so.1")];

    private static readonly Lazy<nint> Loaded = new(Load);

    /// <summary>The library handle, or 0 when OpenAL is not installed.</summary>
    public static nint Handle => Loaded.Value;

    public static T? Export<T>(string name)
        where T : Delegate =>
        Handle != 0 && NativeLibrary.TryGetExport(Handle, name, out var address)
            ? Marshal.GetDelegateForFunctionPointer<T>(address)
            : null;

    private static nint Load()
    {
        foreach (var name in Names)
        {
            if (NativeLibrary.TryLoad(name, typeof(OpenAlLibrary).Assembly, null, out var handle))
            {
                return handle;
            }
        }

        return 0;
    }
}
