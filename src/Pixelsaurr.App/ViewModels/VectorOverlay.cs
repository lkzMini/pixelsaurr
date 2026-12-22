using Pixelsaurr.App.Controls;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Vector;
using Pixelsaurr.Vector;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>
/// One frame of vector tool feedback (selection outlines, transform frame, marquee, snap guides, previews), built on
/// the UI thread in screen coordinates and drawn on the render thread. Paths it holds are never mutated afterwards.
/// </summary>
public sealed class VectorOverlay(Viewport viewport) : ICanvasOverlay
{
    public static readonly SKColor Accent = new(0x1E, 0x90, 0xFF);
    private static readonly SKColor GuideColor = new(0xFF, 0x2D, 0xA0);
    private readonly List<Action<SKCanvas>> _parts = [];

    public SKMatrix ToScreen { get; } = SKMatrix.CreateScaleTranslation((float)viewport.Zoom, (float)viewport.Zoom, (float)viewport.OffsetX, (float)viewport.OffsetY);

    public bool IsEmpty => _parts.Count == 0;

    public void Draw(SKCanvas canvas)
    {
        foreach (var part in _parts)
        {
            part(canvas);
        }
    }

    public SKPoint Screen(Point2 world) => ToScreen.MapPoint(world.ToSkia());

    /// <summary>Thin accent outline of a path given in document coordinates.</summary>
    public void Outline(SKPath worldPath, SKColor? color = null, float width = 1)
    {
        var screen = new SKPath();
        worldPath.Transform(ToScreen, screen);
        var c = color ?? Accent;
        _parts.Add(canvas =>
        {
            using var paint = new SKPaint { Color = c, Style = SKPaintStyle.Stroke, StrokeWidth = width, IsAntialias = true };
            canvas.DrawPath(screen, paint);
        });
    }

    public void Frame(SelectionFrame frame, bool handles)
    {
        var corners = new[] { frame.World(0, 0), frame.World(1, 0), frame.World(1, 1), frame.World(0, 1) }.Select(Screen).ToArray();
        var points = handles ? SelectionFrame.Handles.Select(h => Screen(frame.World(h.U, h.V))).ToArray() : [];
        _parts.Add(canvas =>
        {
            using var line = new SKPaint { Color = Accent, Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            using var path = new SKPath();
            path.AddPoly(corners, close: true);
            canvas.DrawPath(path, line);
            using var fill = new SKPaint { Color = SKColors.White, IsAntialias = true };
            foreach (var p in points)
            {
                var r = SKRect.Create(p.X - 4, p.Y - 4, 8, 8);
                canvas.DrawRect(r, fill);
                canvas.DrawRect(r, line);
            }
        });
    }

    public void Marquee(Rect2 world)
    {
        var a = Screen(new Point2(world.Left, world.Top));
        var b = Screen(new Point2(world.Right, world.Bottom));
        _parts.Add(canvas =>
        {
            var rect = new SKRect(a.X, a.Y, b.X, b.Y);
            using var fill = new SKPaint { Color = Accent.WithAlpha(30) };
            using var line = new SKPaint { Color = Accent, Style = SKPaintStyle.Stroke, StrokeWidth = 1, PathEffect = SKPathEffect.CreateDash([4, 3], 0) };
            canvas.DrawRect(rect, fill);
            canvas.DrawRect(rect, line);
        });
    }

    public void Guides(IReadOnlyList<SnapGuide> guides)
    {
        var lines = guides.Select(g => g.IsVertical
            ? (Screen(new Point2(g.Position, g.From)), Screen(new Point2(g.Position, g.To)))
            : (Screen(new Point2(g.From, g.Position)), Screen(new Point2(g.To, g.Position)))).ToArray();
        if (lines.Length == 0)
        {
            return;
        }

        _parts.Add(canvas =>
        {
            using var paint = new SKPaint { Color = GuideColor, StrokeWidth = 1, IsAntialias = true };
            foreach (var (from, to) in lines)
            {
                canvas.DrawLine(from, to, paint);
            }
        });
    }

    /// <summary>A shape being created, drawn with its real style in document space.</summary>
    public void Preview(VectorDocument document, VectorShape shape)
    {
        var matrix = ToScreen;
        var renderer = new SceneRenderer(document);
        var picture = Record(renderer, shape);
        _parts.Add(canvas =>
        {
            canvas.Save();
            canvas.Concat(matrix);
            canvas.DrawPicture(picture);
            canvas.Restore();
        });
    }

    private static SKPicture Record(SceneRenderer renderer, VectorShape shape)
    {
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(SKRect.Create(-1e6f, -1e6f, 2e6f, 2e6f));
        renderer.Draw(canvas, shape);
        return recorder.EndRecording();
    }

    /// <summary>Anchor squares and handle dots of path nodes (pen and direct selection).</summary>
    public void Nodes(IReadOnlyList<(Point2 Anchor, Point2? In, Point2? Out, bool Selected)> nodes)
    {
        var items = nodes.Select(n => (Screen(n.Anchor), n.In is { } i ? Screen(i) : (SKPoint?)null, n.Out is { } o ? Screen(o) : (SKPoint?)null, n.Selected)).ToArray();
        _parts.Add(canvas =>
        {
            using var line = new SKPaint { Color = Accent, Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true };
            using var fill = new SKPaint { Color = Accent, IsAntialias = true };
            using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
            foreach (var (anchor, handleIn, handleOut, selected) in items)
            {
                foreach (var handle in new[] { handleIn, handleOut })
                {
                    if (handle is { } h)
                    {
                        canvas.DrawLine(anchor, h, line);
                        canvas.DrawCircle(h, 3.5f, fill);
                    }
                }

                var r = SKRect.Create(anchor.X - 3.5f, anchor.Y - 3.5f, 7, 7);
                canvas.DrawRect(r, selected ? fill : white);
                canvas.DrawRect(r, line);
            }
        });
    }
}

/// <summary>
/// The transform frame around the selection: a rectangle in some local space and the matrix to the document.
/// One object shows its own rotated box; several objects show their axis-aligned bounds.
/// </summary>
public sealed record SelectionFrame(Matrix2D ToWorld, Rect2 Local)
{
    /// <summary>Handle positions as fractions of the frame (corners and edge midpoints).</summary>
    public static readonly IReadOnlyList<(double U, double V)> Handles =
        [(0, 0), (0.5, 0), (1, 0), (1, 0.5), (1, 1), (0.5, 1), (0, 1), (0, 0.5)];

    public Point2 World(double u, double v) => ToWorld.Transform(new Point2(Local.X + (u * Local.Width), Local.Y + (v * Local.Height)));

    public Point2 Center => World(0.5, 0.5);
}
