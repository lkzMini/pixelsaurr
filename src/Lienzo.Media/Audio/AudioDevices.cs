using System.Runtime.InteropServices;

namespace Lienzo.Media.Audio;

public sealed record AudioDeviceList(IReadOnlyList<string> Devices, string? DefaultDevice);

/// <summary>
/// Lists OpenAL output and capture devices. Loads the OpenAL library only when called (from Settings),
/// never at startup.
/// </summary>
public static class AudioDevices
{
    private const int AlcDefaultDeviceSpecifier = 0x1004;
    private const int AlcDeviceSpecifier = 0x1005;
    private const int AlcCaptureDeviceSpecifier = 0x310;
    private const int AlcCaptureDefaultDeviceSpecifier = 0x311;
    private const int AlcDefaultAllDevicesSpecifier = 0x1012;
    private const int AlcAllDevicesSpecifier = 0x1013;

    private static readonly string[] LibraryNames = OperatingSystem.IsWindows()
        ? ["soft_oal.dll", "OpenAL32.dll"]
        : OperatingSystem.IsMacOS()
            ? ["libopenal.1.dylib", "libopenal.dylib"]
            : ["libopenal.so.1", "libopenal.so"];

    private static readonly Lazy<Alc?> Library = new(LoadLibrary);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint AlcGetString(nint device, int parameter);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool AlcIsExtensionPresent(nint device, [MarshalAs(UnmanagedType.LPStr)] string name);

    public static bool IsAvailable => Library.Value is not null;

    public static AudioDeviceList ListOutputDevices() =>
        Library.Value?.EnumerateAll == true
            ? Query(AlcAllDevicesSpecifier, AlcDefaultAllDevicesSpecifier)
            : Query(AlcDeviceSpecifier, AlcDefaultDeviceSpecifier);

    public static AudioDeviceList ListInputDevices() =>
        Query(AlcCaptureDeviceSpecifier, AlcCaptureDefaultDeviceSpecifier);

    private static AudioDeviceList Query(int listParameter, int defaultParameter)
    {
        var getString = Library.Value?.GetString;
        if (getString is null)
        {
            return new AudioDeviceList([], null);
        }

        var devices = ReadStringList(getString(0, listParameter));
        var defaultDevice = Marshal.PtrToStringUTF8(getString(0, defaultParameter));
        return new AudioDeviceList(devices, string.IsNullOrEmpty(defaultDevice) ? null : defaultDevice);
    }

    /// <summary>OpenAL returns device lists as UTF-8 strings separated by NUL and terminated by a double NUL.</summary>
    private static List<string> ReadStringList(nint pointer)
    {
        var result = new List<string>();
        if (pointer == 0)
        {
            return result;
        }

        var offset = 0;
        while (true)
        {
            var item = Marshal.PtrToStringUTF8(pointer + offset);
            if (string.IsNullOrEmpty(item))
            {
                return result;
            }

            result.Add(item);
            offset += System.Text.Encoding.UTF8.GetByteCount(item) + 1;
        }
    }

    private static Alc? LoadLibrary()
    {
        foreach (var name in LibraryNames)
        {
            if (NativeLibrary.TryLoad(name, typeof(AudioDevices).Assembly, null, out var handle)
                && NativeLibrary.TryGetExport(handle, "alcGetString", out var getString))
            {
                var enumerateAll = NativeLibrary.TryGetExport(handle, "alcIsExtensionPresent", out var isPresent)
                    && Marshal.GetDelegateForFunctionPointer<AlcIsExtensionPresent>(isPresent)(0, "ALC_ENUMERATE_ALL_EXT");
                return new Alc(Marshal.GetDelegateForFunctionPointer<AlcGetString>(getString), enumerateAll);
            }
        }

        return null;
    }

    private sealed record Alc(AlcGetString GetString, bool EnumerateAll);
}
