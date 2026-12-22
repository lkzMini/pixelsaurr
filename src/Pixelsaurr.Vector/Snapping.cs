using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.Vector;

/// <summary>A guide line shown while snapping: vertical lines have a fixed x, horizontal lines a fixed y.</summary>
public readonly record struct SnapGuide(bool IsVertical, double Position, double From, double To);

public sealed record SnapResult(double Dx, double Dy, IReadOnlyList<SnapGuide> Guides)
{
    public static readonly SnapResult None = new(0, 0, []);
}

public sealed record SnapOptions(bool ToGrid, double GridSize, bool ToObjects, double Tolerance);

/// <summary>Snapping of moved boxes and points to the grid and to other objects' edges and centers.</summary>
public static class Snapping
{
    /// <summary>
    /// Correction for a box being moved: its left/center/right and top/middle/bottom snap to the same lines of
    /// <paramref name="targets"/> (other objects and the artboard) when closer than the tolerance; otherwise its
    /// top-left corner snaps to the grid.
    /// </summary>
    public static SnapResult SnapBox(Rect2 moving, IReadOnlyList<Rect2> targets, SnapOptions options)
    {
        var guides = new List<SnapGuide>();
        var dx = Axis(moving, targets, options, vertical: true, guides);
        var dy = Axis(moving, targets, options, vertical: false, guides);
        var moved = moving with { X = moving.X + dx, Y = moving.Y + dy };
        var shown = guides.Select(g => Extend(g, moved, targets)).ToList();
        return new SnapResult(dx, dy, shown);
    }

    /// <summary>Snaps a single point (shape creation, resize handles) to object lines, then to the grid.</summary>
    public static (Point2 Point, IReadOnlyList<SnapGuide> Guides) SnapPoint(Point2 point, IReadOnlyList<Rect2> targets, SnapOptions options)
    {
        var result = SnapBox(new Rect2(point.X, point.Y, 0, 0), targets, options);
        return (new Point2(point.X + result.Dx, point.Y + result.Dy), result.Guides);
    }

    private static double Axis(Rect2 moving, IReadOnlyList<Rect2> targets, SnapOptions options, bool vertical, List<SnapGuide> guides)
    {
        double[] Lines(Rect2 r) => vertical ? [r.Left, r.CenterX, r.Right] : [r.Top, r.CenterY, r.Bottom];

        if (options.ToObjects)
        {
            var best = double.MaxValue;
            double? line = null;
            foreach (var own in Lines(moving).Distinct())
            {
                foreach (var target in targets)
                {
                    foreach (var candidate in Lines(target))
                    {
                        var delta = candidate - own;
                        if (Math.Abs(delta) <= options.Tolerance && Math.Abs(delta) < Math.Abs(best) - 1e-9)
                        {
                            best = delta;
                            line = candidate;
                        }
                    }
                }
            }

            if (line is { } position)
            {
                guides.Add(new SnapGuide(vertical, position, 0, 0));
                return best;
            }
        }

        if (options.ToGrid && options.GridSize > 0)
        {
            var origin = vertical ? moving.Left : moving.Top;
            return (Math.Round(origin / options.GridSize) * options.GridSize) - origin;
        }

        return 0;
    }

    /// <summary>Stretches a guide over the moved box and every target box that touches the same line.</summary>
    private static SnapGuide Extend(SnapGuide guide, Rect2 moved, IReadOnlyList<Rect2> targets)
    {
        var boxes = targets.Where(t => guide.IsVertical
            ? Math.Abs(t.Left - guide.Position) < 1e-6 || Math.Abs(t.CenterX - guide.Position) < 1e-6 || Math.Abs(t.Right - guide.Position) < 1e-6
            : Math.Abs(t.Top - guide.Position) < 1e-6 || Math.Abs(t.CenterY - guide.Position) < 1e-6 || Math.Abs(t.Bottom - guide.Position) < 1e-6)
            .Append(moved).ToList();
        return guide.IsVertical
            ? guide with { From = boxes.Min(b => b.Top), To = boxes.Max(b => b.Bottom) }
            : guide with { From = boxes.Min(b => b.Left), To = boxes.Max(b => b.Right) };
    }
}

public enum AlignMode
{
    Left,
    CenterHorizontal,
    Right,
    Top,
    CenterVertical,
    Bottom,
}

/// <summary>Align and distribute: translations for each box, in the order given.</summary>
public static class Arrange
{
    /// <summary>Aligns each box to the matching edge or center of <paramref name="reference"/> (the selection's bounds, or the artboard).</summary>
    public static IReadOnlyList<Point2> Align(IReadOnlyList<Rect2> boxes, AlignMode mode, Rect2 reference) =>
        boxes.Select(b => mode switch
        {
            AlignMode.Left => new Point2(reference.Left - b.Left, 0),
            AlignMode.CenterHorizontal => new Point2(reference.CenterX - b.CenterX, 0),
            AlignMode.Right => new Point2(reference.Right - b.Right, 0),
            AlignMode.Top => new Point2(0, reference.Top - b.Top),
            AlignMode.CenterVertical => new Point2(0, reference.CenterY - b.CenterY),
            _ => new Point2(0, reference.Bottom - b.Bottom),
        }).ToList();

    /// <summary>Equal gaps between neighbours; the outermost boxes stay put. Needs at least three boxes.</summary>
    public static IReadOnlyList<Point2> Distribute(IReadOnlyList<Rect2> boxes, bool horizontal)
    {
        var result = new Point2[boxes.Count];
        if (boxes.Count < 3)
        {
            return result;
        }

        var order = Enumerable.Range(0, boxes.Count).OrderBy(i => horizontal ? boxes[i].CenterX : boxes[i].CenterY).ToArray();
        double Start(Rect2 r) => horizontal ? r.Left : r.Top;
        double Size(Rect2 r) => horizontal ? r.Width : r.Height;
        var first = boxes[order[0]];
        var last = boxes[order[^1]];
        var span = Start(last) + Size(last) - Start(first);
        var gap = (span - order.Sum(i => Size(boxes[i]))) / (boxes.Count - 1);
        var cursor = Start(first);
        foreach (var index in order)
        {
            var delta = cursor - Start(boxes[index]);
            result[index] = horizontal ? new Point2(delta, 0) : new Point2(0, delta);
            cursor += Size(boxes[index]) + gap;
        }

        return result;
    }
}
