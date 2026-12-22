using System.Globalization;
using System.Text;
using System.Xml;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

/// <summary>
/// Writes the scene as plain SVG 1.1: groups stay groups, every node keeps its own <c>matrix()</c>, primitives are
/// written as their own elements, text as <c>&lt;text&gt;</c> (or outlines), gradients in objectBoundingBox units and
/// images inline as data URIs. <see cref="SvgImporter"/> reads all of it back.
/// </summary>
public static class SvgExporter
{
    private const string Ns = "http://www.w3.org/2000/svg";

    public static void Write(VectorDocument document, VectorExportOptions options, Stream output)
    {
        var area = VectorExport.Area(document, options);
        using var xml = XmlWriter.Create(output, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
        var writer = new Writer(document, options, xml);
        xml.WriteStartDocument();
        xml.WriteStartElement("svg", Ns);
        xml.WriteAttributeString("xmlns", "xlink", null, "http://www.w3.org/1999/xlink");
        xml.WriteAttributeString("version", "1.1");
        xml.WriteAttributeString("width", Num(area.Width) + "pt");
        xml.WriteAttributeString("height", Num(area.Height) + "pt");
        xml.WriteAttributeString("viewBox", $"{Num(area.X)} {Num(area.Y)} {Num(area.Width)} {Num(area.Height)}");
        writer.WriteContent();
        xml.WriteEndElement();
        xml.WriteEndDocument();
    }

    public static string Num(double value)
    {
        var rounded = Math.Round(value, 6);
        return (rounded == 0 ? 0 : rounded).ToString("0.######", CultureInfo.InvariantCulture);
    }

    /// <summary>SVG path data for a cubic path (lines where a segment has no handles).</summary>
    public static string PathData(PathGeometry geometry)
    {
        var d = new StringBuilder();
        foreach (var figure in geometry.Figures)
        {
            var nodes = figure.Nodes;
            if (nodes.Count == 0)
            {
                continue;
            }

            d.Append('M').Append(Pt(nodes[0].Anchor));
            for (var i = 1; i < nodes.Count; i++)
            {
                AppendSegment(d, nodes[i - 1], nodes[i]);
            }

            if (figure.IsClosed)
            {
                if (nodes.Count > 1 && (nodes[^1].HasOut || nodes[0].HasIn))
                {
                    AppendSegment(d, nodes[^1], nodes[0]);
                }

                d.Append('Z');
            }
        }

        return d.ToString();
    }

    private static void AppendSegment(StringBuilder d, PathNode from, PathNode to)
    {
        if (!from.HasOut && !to.HasIn)
        {
            d.Append('L').Append(Pt(to.Anchor));
        }
        else
        {
            d.Append('C').Append(Pt(from.Out)).Append(' ').Append(Pt(to.In)).Append(' ').Append(Pt(to.Anchor));
        }
    }

    private static string Pt(Point2 p) => Num(p.X) + " " + Num(p.Y);

    private static string Matrix(Matrix2D m) => $"matrix({Num(m.A)} {Num(m.B)} {Num(m.C)} {Num(m.D)} {Num(m.E)} {Num(m.F)})";

    private sealed class Writer(VectorDocument document, VectorExportOptions options, XmlWriter xml)
    {
        private int _gradients;

        public void WriteContent()
        {
            if (options.Selection is { Count: > 0 } selection)
            {
                foreach (var node in SceneOperations.Topmost(SceneOperations.InDrawOrder(document, selection)))
                {
                    WriteNode(node, node.WorldTransform);
                }

                return;
            }

            foreach (var layer in document.Layers)
            {
                WriteNode(layer, layer.Transform);
            }
        }

        private void WriteNode(VectorNode node, Matrix2D transform)
        {
            if (!node.IsVisible || node.Opacity <= 0)
            {
                return;
            }

            switch (node)
            {
                case VectorGroup group:
                    xml.WriteStartElement("g", Ns);
                    WriteId(node);
                    WriteCommon(node, transform);
                    foreach (var child in group.Children)
                    {
                        WriteNode(child, child.Transform);
                    }

                    xml.WriteEndElement();
                    break;
                case VectorShape shape:
                    WriteShape(shape, transform);
                    break;
            }
        }

        private void WriteId(VectorNode node)
        {
            var name = new string(node.Name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
            if (name.Length > 0)
            {
                xml.WriteAttributeString("id", (char.IsLetter(name[0]) ? name : "n" + name) + "-" + node.Id.ToString("N")[..6]);
            }
        }

        private void WriteCommon(VectorNode node, Matrix2D transform)
        {
            if (!transform.IsIdentity)
            {
                xml.WriteAttributeString("transform", Matrix(transform));
            }

            if (node.Opacity < 1)
            {
                xml.WriteAttributeString("opacity", Num(node.Opacity));
            }
        }

        private void WriteShape(VectorShape shape, Matrix2D transform)
        {
            var geometry = shape.Geometry;
            if (geometry is TextGeometry text && options.TextAsPaths)
            {
                using var outline = GeometryBuilder.CreatePath(text);
                geometry = PathConversion.FromSkia(outline);
            }

            var fillId = WriteGradient(geometry.CanFill ? shape.Style.Fill : null);
            var strokeId = WriteGradient(shape.Style.Stroke?.Paint);
            switch (geometry)
            {
                case RectangleGeometry r:
                    xml.WriteStartElement("rect", Ns);
                    xml.WriteAttributeString("width", Num(Math.Abs(r.Width)));
                    xml.WriteAttributeString("height", Num(Math.Abs(r.Height)));
                    if (r.CornerRadius > 0)
                    {
                        var radius = Math.Min(r.CornerRadius, Math.Min(Math.Abs(r.Width), Math.Abs(r.Height)) / 2);
                        xml.WriteAttributeString("rx", Num(radius));
                        xml.WriteAttributeString("ry", Num(radius));
                    }

                    break;
                case EllipseGeometry e:
                    xml.WriteStartElement("ellipse", Ns);
                    xml.WriteAttributeString("cx", Num(e.Width / 2));
                    xml.WriteAttributeString("cy", Num(e.Height / 2));
                    xml.WriteAttributeString("rx", Num(Math.Abs(e.Width / 2)));
                    xml.WriteAttributeString("ry", Num(Math.Abs(e.Height / 2)));
                    break;
                case LineGeometry l:
                    xml.WriteStartElement("line", Ns);
                    xml.WriteAttributeString("x1", Num(l.Start.X));
                    xml.WriteAttributeString("y1", Num(l.Start.Y));
                    xml.WriteAttributeString("x2", Num(l.End.X));
                    xml.WriteAttributeString("y2", Num(l.End.Y));
                    break;
                case PolygonGeometry p:
                    xml.WriteStartElement("polygon", Ns);
                    xml.WriteAttributeString("points", string.Join(" ", GeometryBuilder.PolygonVertices(p).Select(v => Num(v.X) + "," + Num(v.Y))));
                    break;
                case PathGeometry g:
                    xml.WriteStartElement("path", Ns);
                    xml.WriteAttributeString("d", PathData(g));
                    if (g.FillRule == FillRule.EvenOdd)
                    {
                        xml.WriteAttributeString("fill-rule", "evenodd");
                    }

                    break;
                case TextGeometry t:
                    WriteText(shape, t, transform, fillId, strokeId);
                    return;
                case ImageGeometry i:
                    WriteImage(shape, i, transform);
                    return;
            }

            WriteId(shape);
            WriteCommon(shape, transform);
            WriteStyle(shape.Style, geometry.CanFill, fillId, strokeId);
            xml.WriteEndElement();
        }

        private void WriteText(VectorShape shape, TextGeometry text, Matrix2D transform, string? fillId, string? strokeId)
        {
            xml.WriteStartElement("text", Ns);
            WriteId(shape);
            WriteCommon(shape, transform);
            xml.WriteAttributeString("xml", "space", null, "preserve");
            xml.WriteAttributeString("font-family", text.FontFamily);
            xml.WriteAttributeString("font-size", Num(text.FontSize));
            if (text.Bold)
            {
                xml.WriteAttributeString("font-weight", "bold");
            }

            if (text.Italic)
            {
                xml.WriteAttributeString("font-style", "italic");
            }

            if (text.Alignment != TextAlignment.Left)
            {
                xml.WriteAttributeString("text-anchor", text.Alignment == TextAlignment.Center ? "middle" : "end");
            }

            WriteStyle(shape.Style, true, fillId, strokeId);
            using var font = TextLayout.Font(text);
            foreach (var (line, origin) in TextLayout.Layout(text, font))
            {
                xml.WriteStartElement("tspan", Ns);
                xml.WriteAttributeString("x", "0");
                xml.WriteAttributeString("y", Num(origin.Y));
                xml.WriteString(line);
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        private void WriteImage(VectorShape shape, ImageGeometry image, Matrix2D transform)
        {
            if (!document.Images.TryGetValue(image.ImageId, out var bytes))
            {
                return;
            }

            xml.WriteStartElement("image", Ns);
            WriteId(shape);
            WriteCommon(shape, transform);
            xml.WriteAttributeString("width", Num(image.Width));
            xml.WriteAttributeString("height", Num(image.Height));
            xml.WriteAttributeString("preserveAspectRatio", "none");
            var uri = $"data:{MimeType(bytes)};base64,{Convert.ToBase64String(bytes)}";
            xml.WriteAttributeString("href", uri);
            xml.WriteAttributeString("xlink", "href", null, uri);
            xml.WriteEndElement();
        }

        private void WriteStyle(ShapeStyle style, bool canFill, string? fillId, string? strokeId)
        {
            if (!canFill || style.Fill is null)
            {
                xml.WriteAttributeString("fill", "none");
            }
            else
            {
                WritePaint("fill", style.Fill, fillId);
            }

            if (style.Stroke is not { Width: > 0 } stroke)
            {
                return;
            }

            WritePaint("stroke", stroke.Paint, strokeId);
            xml.WriteAttributeString("stroke-width", Num(stroke.Width));
            if (stroke.Cap != StrokeCap.Butt)
            {
                xml.WriteAttributeString("stroke-linecap", stroke.Cap == StrokeCap.Round ? "round" : "square");
            }

            if (stroke.Join != StrokeJoin.Miter)
            {
                xml.WriteAttributeString("stroke-linejoin", stroke.Join == StrokeJoin.Round ? "round" : "bevel");
            }

            if (Math.Abs(stroke.MiterLimit - 4) > 1e-9)
            {
                xml.WriteAttributeString("stroke-miterlimit", Num(stroke.MiterLimit));
            }

            if (stroke.Dash.Count > 0 && stroke.Dash.Any(d => d > 0))
            {
                xml.WriteAttributeString("stroke-dasharray", string.Join(" ", stroke.Dash.Select(Num)));
            }
        }

        private void WritePaint(string attribute, VectorPaint paint, string? gradientId)
        {
            if (gradientId is not null)
            {
                xml.WriteAttributeString(attribute, $"url(#{gradientId})");
                return;
            }

            var color = paint.MainColor;
            xml.WriteAttributeString(attribute, $"#{color.R:x2}{color.G:x2}{color.B:x2}");
            if (color.A < 255)
            {
                xml.WriteAttributeString(attribute + "-opacity", Num(color.A / 255.0));
            }
        }

        /// <summary>Writes a gradient definition right before the element that uses it; returns its id.</summary>
        private string? WriteGradient(VectorPaint? paint)
        {
            if (paint is not GradientPaint gradient)
            {
                return null;
            }

            var id = $"gradient{++_gradients}";
            xml.WriteStartElement("defs", Ns);
            switch (gradient)
            {
                case LinearGradientPaint l:
                    xml.WriteStartElement("linearGradient", Ns);
                    xml.WriteAttributeString("id", id);
                    xml.WriteAttributeString("x1", Num(l.Start.X));
                    xml.WriteAttributeString("y1", Num(l.Start.Y));
                    xml.WriteAttributeString("x2", Num(l.End.X));
                    xml.WriteAttributeString("y2", Num(l.End.Y));
                    break;
                case RadialGradientPaint r:
                    xml.WriteStartElement("radialGradient", Ns);
                    xml.WriteAttributeString("id", id);
                    xml.WriteAttributeString("cx", Num(r.Center.X));
                    xml.WriteAttributeString("cy", Num(r.Center.Y));
                    xml.WriteAttributeString("r", Num(r.Radius));
                    break;
            }

            foreach (var stop in gradient.Stops)
            {
                xml.WriteStartElement("stop", Ns);
                xml.WriteAttributeString("offset", Num(stop.Offset));
                xml.WriteAttributeString("stop-color", $"#{stop.Color.R:x2}{stop.Color.G:x2}{stop.Color.B:x2}");
                if (stop.Color.A < 255)
                {
                    xml.WriteAttributeString("stop-opacity", Num(stop.Color.A / 255.0));
                }

                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
            return id;
        }
    }

    internal static string MimeType(byte[] bytes) => bytes switch
    {
        [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
        [0xFF, 0xD8, ..] => "image/jpeg",
        [0x47, 0x49, 0x46, ..] => "image/gif",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
        _ => "application/octet-stream",
    };
}
