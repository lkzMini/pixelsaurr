using System.Runtime.InteropServices;

namespace Pixelsaurr.Media.Audio;

/// <summary>OpenAL capture device (docs/DECISIONS.md D-030): 48 kHz mono 16-bit, with a one second ring buffer.</summary>
public sealed class OpenAlAudioInput : IAudioInput
{
    private const int FormatMono16 = 0x1101;
    private const int CaptureSamples = 0x312;
    private const int Connected = 0x313;
    private const int BufferFrames = 48000;

    private readonly Api _api;
    private readonly bool _reportsDisconnect;
    private nint _device;

    private OpenAlAudioInput(Api api, nint device)
    {
        _api = api;
        _device = device;
        _reportsDisconnect = api.IsExtensionPresent(device, "ALC_EXT_disconnect");
    }

    /// <summary>Opens <paramref name="deviceName"/>, or the system default when null.</summary>
    /// <exception cref="InvalidOperationException">OpenAL is missing or there is no such capture device.</exception>
    public static OpenAlAudioInput Open(string? deviceName)
    {
        var api = Api.Load() ?? throw new InvalidOperationException("OpenAL is not available.");
        var device = api.OpenDevice(string.IsNullOrWhiteSpace(deviceName) ? null : deviceName, AudioFormat.SampleRate, FormatMono16, BufferFrames);
        return device != 0
            ? new OpenAlAudioInput(api, device)
            : throw new InvalidOperationException($"OpenAL could not open capture device '{deviceName ?? "default"}'.");
    }

    public bool IsConnected => !_reportsDisconnect || Query(Connected) != 0;

    public int AvailableFrames => Query(CaptureSamples);

    public void StartCapture() => _api.Start(Device);

    public unsafe int Read(Span<short> destination)
    {
        var frames = Math.Min(AvailableFrames, destination.Length);
        if (frames <= 0)
        {
            return 0;
        }

        fixed (short* pointer = destination)
        {
            _api.Samples(Device, (nint)pointer, frames);
        }

        return frames;
    }

    public void StopCapture() => _api.Stop(Device);

    public void Dispose()
    {
        if (_device != 0)
        {
            _api.CloseDevice(_device);
            _device = 0;
        }
    }

    private nint Device => _device != 0 ? _device : throw new ObjectDisposedException(nameof(OpenAlAudioInput));

    private unsafe int Query(int parameter)
    {
        var value = 0;
        _api.GetInteger(Device, parameter, 1, (nint)(&value));
        return value;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint OpenDeviceFunction([MarshalAs(UnmanagedType.LPUTF8Str)] string? name, uint frequency, int format, int bufferFrames);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte CloseDeviceFunction(nint device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DeviceFunction(nint device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SamplesFunction(nint device, nint buffer, int frames);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GetIntegerFunction(nint device, int parameter, int size, nint values);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte IsExtensionPresentFunction(nint device, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    private sealed record Api(
        OpenDeviceFunction OpenDevice,
        CloseDeviceFunction CloseDevice,
        DeviceFunction Start,
        DeviceFunction Stop,
        SamplesFunction Samples,
        GetIntegerFunction GetInteger,
        IsExtensionPresentFunction Present)
    {
        public bool IsExtensionPresent(nint device, string name) => Present(device, name) != 0;

        public static Api? Load()
        {
            var open = OpenAlLibrary.Export<OpenDeviceFunction>("alcCaptureOpenDevice");
            var close = OpenAlLibrary.Export<CloseDeviceFunction>("alcCaptureCloseDevice");
            var start = OpenAlLibrary.Export<DeviceFunction>("alcCaptureStart");
            var stop = OpenAlLibrary.Export<DeviceFunction>("alcCaptureStop");
            var samples = OpenAlLibrary.Export<SamplesFunction>("alcCaptureSamples");
            var integer = OpenAlLibrary.Export<GetIntegerFunction>("alcGetIntegerv");
            var present = OpenAlLibrary.Export<IsExtensionPresentFunction>("alcIsExtensionPresent");
            return open is null || close is null || start is null || stop is null || samples is null || integer is null || present is null
                ? null
                : new Api(open, close, start, stop, samples, integer, present);
        }
    }
}
