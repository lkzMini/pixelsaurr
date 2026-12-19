using System.Runtime.InteropServices;
using SkiaSharp;

/// <summary>
/// An OpenGL context with no window or display (EGL on Mesa's surfaceless platform), so the benchmark can render
/// with Skia's GPU backend on the real GPU, like the app does, without opening anything on screen.
/// </summary>
internal sealed partial class HeadlessGl : IDisposable
{
    private const int EglPlatformSurfacelessMesa = 0x31DD;
    private const int EglOpenGlApi = 0x30A2;
    private const int EglRenderableType = 0x3040;
    private const int EglOpenGlBit = 0x0008;
    private const int EglNone = 0x3038;

    private readonly IntPtr _display;
    private readonly IntPtr _context;

    private HeadlessGl(IntPtr display, IntPtr context, GRContext gr, string renderer)
    {
        _display = display;
        _context = context;
        Context = gr;
        Renderer = renderer;
    }

    public GRContext Context { get; }

    public string Renderer { get; }

    public static HeadlessGl? TryCreate()
    {
        try
        {
            var display = eglGetPlatformDisplay(EglPlatformSurfacelessMesa, IntPtr.Zero, IntPtr.Zero);
            if (display == IntPtr.Zero || !eglInitialize(display, out _, out _) || !eglBindAPI(EglOpenGlApi))
            {
                Console.Error.WriteLine($"EGL: no surfaceless display (0x{eglGetError():X})");
                return null;
            }

            var attributes = new[] { EglRenderableType, EglOpenGlBit, EglNone };
            var configs = new IntPtr[1];
            var config = eglChooseConfig(display, attributes, configs, 1, out var count) && count > 0 ? configs[0] : IntPtr.Zero;
            var context = eglCreateContext(display, config, IntPtr.Zero, [EglNone]);
            if (context == IntPtr.Zero || !eglMakeCurrent(display, IntPtr.Zero, IntPtr.Zero, context))
            {
                Console.Error.WriteLine($"EGL: could not make the context current (0x{eglGetError():X})");
                return null;
            }

            var gr = GRContext.CreateGl(GRGlInterface.CreateOpenGl(eglGetProcAddress));
            if (gr is null)
            {
                Console.Error.WriteLine("Skia: could not create the OpenGL context");
                return null;
            }

            var renderer = Marshal.PtrToStringAnsi(glGetString(0x1F01)) ?? "?";
            return new HeadlessGl(display, context, gr, renderer);
        }
        catch (DllNotFoundException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        Context.Dispose();
        eglMakeCurrent(_display, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        eglDestroyContext(_display, _context);
        eglTerminate(_display);
    }

    [LibraryImport("libEGL.so.1")]
    private static partial IntPtr eglGetPlatformDisplay(int platform, IntPtr nativeDisplay, IntPtr attributes);

    [LibraryImport("libEGL.so.1")]
    [return: MarshalAs(UnmanagedType.I4)]
    private static partial bool eglInitialize(IntPtr display, out int major, out int minor);

    [LibraryImport("libEGL.so.1")]
    [return: MarshalAs(UnmanagedType.I4)]
    private static partial bool eglBindAPI(int api);

    [LibraryImport("libEGL.so.1")]
    [return: MarshalAs(UnmanagedType.I4)]
    private static partial bool eglChooseConfig(IntPtr display, int[] attributes, [Out] IntPtr[] configs, int size, out int count);

    [LibraryImport("libEGL.so.1")]
    private static partial IntPtr eglCreateContext(IntPtr display, IntPtr config, IntPtr share, int[] attributes);

    [LibraryImport("libEGL.so.1")]
    [return: MarshalAs(UnmanagedType.I4)]
    private static partial bool eglMakeCurrent(IntPtr display, IntPtr draw, IntPtr read, IntPtr context);

    [LibraryImport("libEGL.so.1")]
    [return: MarshalAs(UnmanagedType.I4)]
    private static partial bool eglDestroyContext(IntPtr display, IntPtr context);

    [LibraryImport("libEGL.so.1")]
    [return: MarshalAs(UnmanagedType.I4)]
    private static partial bool eglTerminate(IntPtr display);

    [LibraryImport("libEGL.so.1")]
    private static partial int eglGetError();

    [LibraryImport("libEGL.so.1", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr eglGetProcAddress(string name);

    [LibraryImport("libGL.so.1")]
    private static partial IntPtr glGetString(int name);
}
