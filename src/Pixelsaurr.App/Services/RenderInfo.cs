using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;

namespace Pixelsaurr.App.Services;

public sealed record RenderBackend(bool IsGpu, string Api, string Renderer, string Version)
{
    public override string ToString() => IsGpu ? $"GPU · {Api} · {Renderer} · {Version}" : $"Software · {Api}";
}

/// <summary>Reports which backend Avalonia/Skia really renders with, read from inside a frame.</summary>
public static class RenderInfo
{
    public static RenderBackend? Current { get; private set; }

    public static event Action<RenderBackend>? Detected;

    internal static void Report(RenderBackend backend)
    {
        if (Current is not null)
        {
            return;
        }

        Current = backend;
        Log.Info($"Render backend: {backend}");
        Detected?.Invoke(backend);
    }
}

/// <summary>Invisible 1×1 control that draws one probe frame.</summary>
public sealed class RenderProbe : Control
{
    public RenderProbe()
    {
        Width = 1;
        Height = 1;
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context)
    {
        if (RenderInfo.Current is null)
        {
            context.Custom(new ProbeOperation());
        }
    }

    private sealed class ProbeOperation : ICustomDrawOperation
    {
        public Rect Bounds => new(0, 0, 1, 1);

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Dispose()
        {
        }

        public void Render(ImmediateDrawingContext context)
        {
            var backend = Detect(context);
            Dispatcher.UIThread.Post(() => RenderInfo.Report(backend));
        }

        private static RenderBackend Detect(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature)
            {
                return new RenderBackend(false, "unknown", "", "");
            }

            using var lease = feature.Lease();
            if (lease.GrContext is not { } gr)
            {
                return new RenderBackend(false, "Skia raster", "", "");
            }

            using var api = lease.TryLeasePlatformGraphicsApi();
            if (api?.Context is IGlContext gl)
            {
                return new RenderBackend(true, "OpenGL", gl.GlInterface.Renderer ?? "", gl.GlInterface.Version ?? "");
            }

            return new RenderBackend(true, gr.Backend.ToString(), api?.Context.GetType().Name ?? "", "");
        }
    }
}
