using System.Runtime.InteropServices;
using SkiaSharp;

/// <summary>
/// The Windows counterpart of <see cref="HeadlessGl"/>: the same ANGLE library and Direct3D 11 that Avalonia draws
/// with, without a window.
/// </summary>
internal sealed unsafe class HeadlessAngle : IDisposable
{
    private const int PlatformAngle = 0x3202;
    private const int PlatformAngleType = 0x3203;
    private const int PlatformAngleD3D11 = 0x3208;
    private const int OpenGlEsApi = 0x30A0;
    private const int RenderableType = 0x3040;
    private const int OpenGlEs2Bit = 0x0004;
    private const int SurfaceType = 0x3033;
    private const int PbufferBit = 0x0001;
    private const int ContextClientVersion = 0x3098;
    private const int WidthAttribute = 0x3057;
    private const int HeightAttribute = 0x3056;
    private const int None = 0x3038;
    private const int GlRenderer = 0x1F01;

    private HeadlessAngle(GRContext context, string renderer)
    {
        Context = context;
        Renderer = renderer;
    }

    public GRContext Context { get; }

    public string Renderer { get; }

    public static HeadlessAngle? TryCreate()
    {
        if (!NativeLibrary.TryLoad("av_libglesv2", typeof(HeadlessAngle).Assembly, null, out var angle))
        {
            return null;
        }

        nint Export(string name) => NativeLibrary.GetExport(angle, name);
        var getProcAddress = (delegate* unmanaged<byte*, nint>)Export("EGL_GetProcAddress");
        nint Function(string name)
        {
            fixed (byte* text = System.Text.Encoding.ASCII.GetBytes(name + '\0'))
            {
                return getProcAddress(text);
            }
        }

        fixed (int* platform = new[] { PlatformAngleType, PlatformAngleD3D11, None })
        fixed (int* wanted = new[] { SurfaceType, PbufferBit, RenderableType, OpenGlEs2Bit, None })
        fixed (int* version = new[] { ContextClientVersion, 3, None })
        fixed (int* size = new[] { WidthAttribute, 16, HeightAttribute, 16, None })
        {
            var display = ((delegate* unmanaged<int, nint, int*, nint>)Export("EGL_GetPlatformDisplayEXT"))(PlatformAngle, 0, platform);
            int major, minor, count;
            nint config;
            if (display == 0
                || ((delegate* unmanaged<nint, int*, int*, int>)Export("EGL_Initialize"))(display, &major, &minor) == 0
                || ((delegate* unmanaged<int, int>)Export("EGL_BindAPI"))(OpenGlEsApi) == 0
                || ((delegate* unmanaged<nint, int*, nint*, int, int*, int>)Export("EGL_ChooseConfig"))(display, wanted, &config, 1, &count) == 0
                || count == 0)
            {
                return null;
            }

            var context = ((delegate* unmanaged<nint, nint, nint, int*, nint>)Export("EGL_CreateContext"))(display, config, 0, version);
            var surface = ((delegate* unmanaged<nint, nint, int*, nint>)Export("EGL_CreatePbufferSurface"))(display, config, size);
            if (((delegate* unmanaged<nint, nint, nint, nint, int>)Export("EGL_MakeCurrent"))(display, surface, surface, context) == 0)
            {
                return null;
            }
        }

        if (GRContext.CreateGl(GRGlInterface.CreateGles(Function)) is not { } skia)
        {
            return null;
        }

        var renderer = Marshal.PtrToStringAnsi(((delegate* unmanaged<int, nint>)Function("glGetString"))(GlRenderer)) ?? "?";
        return new HeadlessAngle(skia, renderer);
    }

    public void Dispose() => Context.Dispose();
}
