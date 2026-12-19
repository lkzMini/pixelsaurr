using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Lienzo.Core.Documents;
using Lienzo.Core.Vector;
using SkiaSharp;

namespace Lienzo.Vector;

/// <summary>Result of reading an SVG: editable nodes in document units, the page size, embedded images and warnings.</summary>
/// <param name="Warnings">Unsupported features that were skipped (shown to the user, never fatal).</param>
public sealed record SvgImport(double Width, double Height, IReadOnlyList<VectorNode> Nodes, IReadOnlyDictionary<string, byte[]> Images, IReadOnlyList<string> Warnings);

/// <summary>
/// Reads SVG into editable objects: groups, rect, circle, ellipse, line, polyline, polygon, path, text/tspan, image
/// and use; fills and strokes (solid, linear and radial gradients), opacity, transforms, viewBox, inherited
/// presentation attributes, <c>style</c> and simple <c>&lt;style&gt;</c> rules (tag, .class, #id). Filters, masks,
/// clip paths, patterns and markers are skipped and reported. One document unit is one SVG user unit (px = pt, as
/// in other illustration tools); absolute page sizes (mm, in…) scale the content through the viewBox.
/// </summary>
public static partial class SvgImporter
{
    private const int MaxUseDepth = 8;

    private static readonly HashSet<string> Skipped = ["defs", "symbol", "clipPath", "mask", "pattern", "marker", "filter", "metadata",
        "title", "desc", "style", "linearGradient", "radialGradient", "script", "foreignObject", "namedview"];

    private static readonly string[] Inherited = ["fill", "fill-opacity", "fill-rule", "stroke", "stroke-width", "stroke-opacity", "stroke-dasharray",
        "stroke-linecap", "stroke-linejoin", "stroke-miterlimit", "font-family", "font-size", "font-weight", "font-style", "text-anchor",
        "visibility", "color"];

    /// <param name="name">Names an object that has no id, from its kind: Rectangle, Ellipse, Line, Polygon, Path, Text,
    /// Image or Group (default: the kind itself). The app passes localized, numbered names.</param>
    public static SvgImport Load(string path, Func<string, string>? name = null)
    {
        using var stream = File.OpenRead(path);
        return Load(stream, Path.GetDirectoryName(Path.GetFullPath(path)), name);
    }

    /// <param name="baseDirectory">Where relative image references are looked up (null: they are skipped).</param>
    /// <param name="name">See <see cref="Load(string, Func{string, string})"/>.</param>
    public static SvgImport Load(Stream stream, string? baseDirectory = null, Func<string, string>? name = null)
    {
        XDocument xml;
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            xml = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new InvalidDataException($"The SVG is not valid XML: {e.Message}", e);
        }

        if (xml.Root is not { } root || root.Name.LocalName != "svg")
        {
            throw new InvalidDataException("The file is not an SVG (the root element is not <svg>).");
        }

        return new Reader(root, baseDirectory, name ?? (kind => kind)).Read();
    }

    private sealed class Reader
    {
        private readonly XElement _root;
        private readonly string? _baseDirectory;
        private readonly Func<string, string> _name;
        private readonly Dictionary<string, XElement> _ids = [];
        private readonly List<(string Selector, Dictionary<string, string> Declarations, int Specificity, int Order)> _rules = [];
        private readonly Dictionary<string, byte[]> _images = [];
        private readonly SortedSet<string> _warnings = [];

        public Reader(XElement root, string? baseDirectory, Func<string, string> name)
        {
            _root = root;
            _baseDirectory = baseDirectory;
            _name = name;
            foreach (var element in root.DescendantsAndSelf())
            {
                if (element.Attribute("id")?.Value is { Length: > 0 } id)
                {
                    _ids.TryAdd(id, element);
                }

                if (element.Name.LocalName == "style")
                {
                    ParseCss(element.Value);
                }
            }
        }

        public SvgImport Read()
        {
            var width = Length(_root.Attribute("width")?.Value);
            var height = Length(_root.Attribute("height")?.Value);
            var viewBox = ViewBox(_root);
            var pageWidth = width ?? viewBox?.Width ?? 300;
            var pageHeight = height ?? viewBox?.Height ?? 150;
            var rootMatrix = viewBox is { } vb ? ViewBoxMatrix(vb, pageWidth, pageHeight) : Matrix2D.Identity;

            var style = new Dictionary<string, string>();
            Cascade(_root, style);
            var nodes = new List<VectorNode>();
            foreach (var child in _root.Elements())
            {
                if (Build(child, style, 0) is { } node)
                {
                    node.Transform *= rootMatrix;
                    nodes.Add(node);
                }
            }

            return new SvgImport(pageWidth, pageHeight, nodes, _images, [.. _warnings]);
        }

        private static Matrix2D ViewBoxMatrix(Rect2 vb, double width, double height)
        {
            if (vb.Width <= 0 || vb.Height <= 0)
            {
                return Matrix2D.Identity;
            }

            var scale = Math.Min(width / vb.Width, height / vb.Height);
            var dx = (width - (vb.Width * scale)) / 2;
            var dy = (height - (vb.Height * scale)) / 2;
            return Matrix2D.Translation(-vb.X, -vb.Y) * Matrix2D.Scale(scale, scale) * Matrix2D.Translation(dx, dy);
        }

        private static Rect2? ViewBox(XElement element)
        {
            var parts = Numbers(element.Attribute("viewBox")?.Value);
            return parts.Count == 4 ? new Rect2(parts[0], parts[1], parts[2], parts[3]) : null;
        }

        // ---- Styles ------------------------------------------------------------------------------------------

        private void ParseCss(string css)
        {
            css = CssComment().Replace(css, string.Empty);
            foreach (Match rule in CssRule().Matches(css))
            {
                var declarations = Declarations(rule.Groups[2].Value);
                foreach (var selector in rule.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (SimpleSelector().IsMatch(selector))
                    {
                        var specificity = selector.StartsWith('#') ? 100 : selector.Contains('.', StringComparison.Ordinal) ? 10 : 1;
                        _rules.Add((selector, declarations, specificity, _rules.Count));
                    }
                    else
                    {
                        _warnings.Add($"CSS selector \"{selector}\"");
                    }
                }
            }
        }

        private static Dictionary<string, string> Declarations(string text)
        {
            var result = new Dictionary<string, string>();
            foreach (var declaration in text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = declaration.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    result[declaration[..colon].Trim()] = declaration[(colon + 1)..].Replace("!important", string.Empty, StringComparison.Ordinal).Trim();
                }
            }

            return result;
        }

        private static bool Matches(XElement element, string selector)
        {
            var tag = element.Name.LocalName;
            if (selector.StartsWith('#'))
            {
                return element.Attribute("id")?.Value == selector[1..];
            }

            var dot = selector.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0)
            {
                return selector == tag || selector == "*";
            }

            if (dot > 0 && selector[..dot] != tag)
            {
                return false;
            }

            var classes = (element.Attribute("class")?.Value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return selector[(dot + 1)..].Split('.').All(c => classes.Contains(c));
        }

        /// <summary>Own properties: presentation attributes, then style sheet rules, then the style attribute.</summary>
        private Dictionary<string, string> Own(XElement element)
        {
            var own = new Dictionary<string, string>();
            foreach (var attribute in element.Attributes())
            {
                if (!attribute.IsNamespaceDeclaration && attribute.Name.Namespace == XNamespace.None)
                {
                    own[attribute.Name.LocalName] = attribute.Value.Trim();
                }
            }

            foreach (var rule in _rules.Where(r => Matches(element, r.Selector)).OrderBy(r => r.Specificity).ThenBy(r => r.Order))
            {
                foreach (var (key, value) in rule.Declarations)
                {
                    own[key] = value;
                }
            }

            if (element.Attribute("style")?.Value is { } inline)
            {
                foreach (var (key, value) in Declarations(inline))
                {
                    own[key] = value;
                }
            }

            return own;
        }

        /// <summary>Copies the element's inheritable properties over the parent's (in place) and returns its own.</summary>
        private Dictionary<string, string> Cascade(XElement element, Dictionary<string, string> inherited)
        {
            var own = Own(element);
            foreach (var key in Inherited)
            {
                if (own.TryGetValue(key, out var value) && value != "inherit")
                {
                    inherited[key] = value;
                }
            }

            return own;
        }

        // ---- Elements ----------------------------------------------------------------------------------------

        private VectorNode? Build(XElement element, Dictionary<string, string> parentStyle, int useDepth)
        {
            var tag = element.Name.LocalName;
            if (Skipped.Contains(tag) || element.Name.Namespace != XNamespace.None && element.Name.Namespace != (XNamespace)"http://www.w3.org/2000/svg")
            {
                return null;
            }

            var style = new Dictionary<string, string>(parentStyle);
            var own = Cascade(element, style);
            if (own.GetValueOrDefault("display") == "none")
            {
                return null;
            }

            foreach (var unsupported in new[] { "filter", "mask", "clip-path" })
            {
                if (own.TryGetValue(unsupported, out var value) && value != "none")
                {
                    _warnings.Add(unsupported);
                }
            }

            var transform = ParseTransform(own.GetValueOrDefault("transform"));
            VectorNode? node = tag switch
            {
                "g" or "a" or "switch" => Group(element, style, useDepth),
                "svg" => NestedSvg(element, style, useDepth, ref transform),
                "use" => Use(element, style, useDepth, ref transform),
                "rect" => Rect(own, style),
                "circle" => Circle(own, style),
                "ellipse" => Ellipse(own, style),
                "line" => Line(own, style),
                "polyline" or "polygon" => Poly(own, style, tag == "polygon"),
                "path" => PathElement(own, style),
                "text" => Text(element, own, style),
                "image" => Image(own),
                _ => Unknown(tag),
            };
            if (node is null)
            {
                return null;
            }

            node.Transform *= transform;
            if (own.TryGetValue("opacity", out var opacity) && Number(opacity) is { } o)
            {
                node.Opacity = Math.Clamp(o, 0, 1);
            }

            if (style.GetValueOrDefault("visibility") is "hidden" or "collapse" && node is VectorShape)
            {
                node.IsVisible = false;
            }

            if (element.Attribute("id")?.Value is { Length: > 0 } id)
            {
                node.Name = id;
            }

            return node;
        }

        private VectorNode? Unknown(string tag)
        {
            _warnings.Add($"<{tag}>");
            return null;
        }

        private VectorGroup? Group(XElement element, Dictionary<string, string> style, int useDepth)
        {
            var group = new VectorGroup(Name(element, "Group"));
            foreach (var child in element.Elements())
            {
                if (Build(child, style, useDepth) is { } node)
                {
                    group.Children.Add(node);
                }
            }

            return group.Children.Count == 0 ? null : group;
        }

        private VectorGroup? NestedSvg(XElement element, Dictionary<string, string> style, int useDepth, ref Matrix2D transform)
        {
            var x = Length(element.Attribute("x")?.Value) ?? 0;
            var y = Length(element.Attribute("y")?.Value) ?? 0;
            var group = Group(element, style, useDepth);
            if (group is not null && ViewBox(element) is { } vb)
            {
                var w = Length(element.Attribute("width")?.Value) ?? vb.Width;
                var h = Length(element.Attribute("height")?.Value) ?? vb.Height;
                group.Transform = ViewBoxMatrix(vb, w, h);
            }

            transform = Matrix2D.Translation(x, y) * transform;
            return group;
        }

        private VectorNode? Use(XElement element, Dictionary<string, string> style, int useDepth, ref Matrix2D transform)
        {
            var href = Href(element);
            if (useDepth >= MaxUseDepth || href is null || !href.StartsWith('#') || !_ids.TryGetValue(href[1..], out var target))
            {
                return null;
            }

            var x = Length(element.Attribute("x")?.Value) ?? 0;
            var y = Length(element.Attribute("y")?.Value) ?? 0;
            transform = Matrix2D.Translation(x, y) * transform;
            if (target.Name.LocalName == "symbol")
            {
                var group = Group(target, style, useDepth + 1);
                if (group is not null && ViewBox(target) is { } vb)
                {
                    var w = Length(element.Attribute("width")?.Value) ?? vb.Width;
                    var h = Length(element.Attribute("height")?.Value) ?? vb.Height;
                    group.Transform = ViewBoxMatrix(vb, w, h);
                }

                return group;
            }

            return Build(target, style, useDepth + 1);
        }

        private VectorShape? Rect(Dictionary<string, string> own, Dictionary<string, string> style)
        {
            var w = Length(own.GetValueOrDefault("width")) ?? 0;
            var h = Length(own.GetValueOrDefault("height")) ?? 0;
            if (w <= 0 || h <= 0)
            {
                return null;
            }

            var rx = Length(own.GetValueOrDefault("rx"));
            var ry = Length(own.GetValueOrDefault("ry"));
            var radius = Math.Min(rx ?? ry ?? 0, ry ?? rx ?? 0);
            if (rx is { } a && ry is { } b && Math.Abs(a - b) > 1e-6)
            {
                _warnings.Add("rect rx ≠ ry");
            }

            return Shape("Rectangle", new RectangleGeometry(w, h, radius), style, Offset(own, "x", "y"));
        }

        private VectorShape? Circle(Dictionary<string, string> own, Dictionary<string, string> style)
        {
            var r = Length(own.GetValueOrDefault("r")) ?? 0;
            return r <= 0 ? null : Shape("Ellipse", new EllipseGeometry(2 * r, 2 * r), style, Center(own, r, r));
        }

        private VectorShape? Ellipse(Dictionary<string, string> own, Dictionary<string, string> style)
        {
            var rx = Length(own.GetValueOrDefault("rx"));
            var ry = Length(own.GetValueOrDefault("ry"));
            var a = rx ?? ry ?? 0;
            var b = ry ?? rx ?? 0;
            return a <= 0 || b <= 0 ? null : Shape("Ellipse", new EllipseGeometry(2 * a, 2 * b), style, Center(own, a, b));
        }

        private static Matrix2D Center(Dictionary<string, string> own, double rx, double ry) =>
            Matrix2D.Translation((Length(own.GetValueOrDefault("cx")) ?? 0) - rx, (Length(own.GetValueOrDefault("cy")) ?? 0) - ry);

        private static Matrix2D Offset(Dictionary<string, string> own, string x, string y) =>
            Matrix2D.Translation(Length(own.GetValueOrDefault(x)) ?? 0, Length(own.GetValueOrDefault(y)) ?? 0);

        private VectorShape? Line(Dictionary<string, string> own, Dictionary<string, string> style) =>
            Shape("Line", new LineGeometry(
                new Point2(Length(own.GetValueOrDefault("x1")) ?? 0, Length(own.GetValueOrDefault("y1")) ?? 0),
                new Point2(Length(own.GetValueOrDefault("x2")) ?? 0, Length(own.GetValueOrDefault("y2")) ?? 0)), style, Matrix2D.Identity);

        private VectorShape? Poly(Dictionary<string, string> own, Dictionary<string, string> style, bool closed)
        {
            var numbers = Numbers(own.GetValueOrDefault("points"));
            var nodes = Enumerable.Range(0, numbers.Count / 2).Select(i => PathNode.Corner(numbers[2 * i], numbers[(2 * i) + 1])).ToList();
            return nodes.Count < 2 ? null : Shape(closed ? "Polygon" : "Path", new PathGeometry([new PathFigure(nodes, closed)], FillRuleOf(style)), style, Matrix2D.Identity);
        }

        private VectorShape? PathElement(Dictionary<string, string> own, Dictionary<string, string> style)
        {
            if (own.GetValueOrDefault("d") is not { Length: > 0 } d)
            {
                return null;
            }

            using var path = SKPath.ParseSvgPathData(d);
            if (path is null || path.IsEmpty)
            {
                _warnings.Add("path data");
                return null;
            }

            var geometry = PathConversion.FromSkia(path) with { FillRule = FillRuleOf(style) };
            return geometry.Figures.Count == 0 ? null : Shape("Path", geometry, style, Matrix2D.Identity);
        }

        private static FillRule FillRuleOf(Dictionary<string, string> style) => style.GetValueOrDefault("fill-rule") == "evenodd" ? FillRule.EvenOdd : FillRule.NonZero;

        private VectorShape? Text(XElement element, Dictionary<string, string> own, Dictionary<string, string> style)
        {
            var lines = new List<string>();
            var x = Numbers(own.GetValueOrDefault("x")).FirstOrDefault();
            var y = Numbers(own.GetValueOrDefault("y")).FirstOrDefault();
            var spans = element.Elements().Where(e => e.Name.LocalName == "tspan").ToList();
            if (spans.Count > 0 && spans.All(s => s.Attribute("x") is not null || s.Attribute("dy") is not null))
            {
                if (element.Attribute("x") is null && element.Attribute("y") is null)
                {
                    x = Numbers(spans[0].Attribute("x")?.Value).FirstOrDefault();
                    y = Numbers(spans[0].Attribute("y")?.Value).FirstOrDefault();
                }

                lines.AddRange(spans.Select(s => s.Value));
            }
            else
            {
                lines.Add(string.Concat(element.DescendantNodes().OfType<XText>().Select(t => t.Value)));
            }

            if (element.Attribute(XNamespace.Xml + "space")?.Value != "preserve")
            {
                lines = lines.Select(l => Whitespace().Replace(l.Trim(), " ")).ToList();
            }

            if (lines.All(string.IsNullOrEmpty))
            {
                return null;
            }

            var family = (style.GetValueOrDefault("font-family") ?? "sans-serif").Split(',')[0].Trim().Trim('\'', '"');
            var size = Length(style.GetValueOrDefault("font-size")) ?? 16;
            var weight = style.GetValueOrDefault("font-weight");
            var bold = weight is "bold" or "bolder" || (int.TryParse(weight, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) && w >= 600);
            var italic = style.GetValueOrDefault("font-style") is "italic" or "oblique";
            var alignment = style.GetValueOrDefault("text-anchor") switch
            {
                "middle" => TextAlignment.Center,
                "end" => TextAlignment.Right,
                _ => TextAlignment.Left,
            };
            var text = new TextGeometry(string.Join('\n', lines), family, size, bold, italic, alignment);
            return Shape("Text", text, style, Matrix2D.Translation(x, y));
        }

        private VectorShape? Image(Dictionary<string, string> own)
        {
            var w = Length(own.GetValueOrDefault("width"));
            var h = Length(own.GetValueOrDefault("height"));
            var href = own.GetValueOrDefault("href") ?? own.GetValueOrDefault("xlink:href");
            var bytes = href is null ? null : ImageBytes(href);
            if (bytes is null)
            {
                _warnings.Add("<image> (linked file not found)");
                return null;
            }

            if (w is null || h is null)
            {
                using var decoded = SKImage.FromEncodedData(bytes);
                w ??= decoded?.Width;
                h ??= decoded?.Height;
            }

            if (w is not > 0 || h is not > 0)
            {
                return null;
            }

            var id = Guid.NewGuid().ToString("N");
            _images[id] = bytes;
            return new VectorShape(_name("Image"), new ImageGeometry(id, w.Value, h.Value), new ShapeStyle(null, null)) { Transform = Offset(own, "x", "y") };
        }

        private byte[]? ImageBytes(string href)
        {
            if (href.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var comma = href.IndexOf(',', StringComparison.Ordinal);
                if (comma < 0 || !href[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                try
                {
                    return Convert.FromBase64String(Whitespace().Replace(href[(comma + 1)..], string.Empty));
                }
                catch (FormatException)
                {
                    return null;
                }
            }

            if (_baseDirectory is null || href.Contains("://", StringComparison.Ordinal))
            {
                return null;
            }

            var path = Path.GetFullPath(Path.Combine(_baseDirectory, Uri.UnescapeDataString(href.Replace("file://", string.Empty, StringComparison.Ordinal))));
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        private static string? Href(XElement element) =>
            element.Attribute("href")?.Value ?? element.Attribute(XNamespace.Get("http://www.w3.org/1999/xlink") + "href")?.Value;

        private string Name(XElement element, string kind) => element.Attribute("id")?.Value ?? _name(kind);

        // ---- Paint -------------------------------------------------------------------------------------------

        private VectorShape Shape(string kind, ShapeGeometry geometry, Dictionary<string, string> style, Matrix2D offset)
        {
            var bounds = GeometryBuilder.LocalBounds(geometry);
            var userBounds = offset.TransformBounds(bounds);
            var fillOpacity = Number(style.GetValueOrDefault("fill-opacity")) ?? 1;
            var fill = geometry.CanFill ? Paint(style.GetValueOrDefault("fill") ?? "black", style, fillOpacity, userBounds) : null;
            StrokeStyle? stroke = null;
            if (Paint(style.GetValueOrDefault("stroke") ?? "none", style, Number(style.GetValueOrDefault("stroke-opacity")) ?? 1, userBounds) is { } strokePaint)
            {
                var width = Length(style.GetValueOrDefault("stroke-width")) ?? 1;
                var dash = style.GetValueOrDefault("stroke-dasharray") is { } d && d != "none" ? Numbers(d) : [];
                stroke = new StrokeStyle(strokePaint, width, dash,
                    style.GetValueOrDefault("stroke-linecap") switch { "round" => StrokeCap.Round, "square" => StrokeCap.Square, _ => StrokeCap.Butt },
                    style.GetValueOrDefault("stroke-linejoin") switch { "round" => StrokeJoin.Round, "bevel" => StrokeJoin.Bevel, _ => StrokeJoin.Miter },
                    Number(style.GetValueOrDefault("stroke-miterlimit")) ?? 4);
            }

            return new VectorShape(_name(kind), geometry, new ShapeStyle(fill, stroke)) { Transform = offset };
        }

        private VectorPaint? Paint(string value, Dictionary<string, string> style, double opacity, Rect2 userBounds)
        {
            value = value.Trim();
            if (value.StartsWith("url(", StringComparison.Ordinal))
            {
                var close = value.IndexOf(')', StringComparison.Ordinal);
                var id = value[4..Math.Max(4, close)].Trim().Trim('\'', '"').TrimStart('#');
                if (_ids.TryGetValue(id, out var server) && Gradient(server, opacity, userBounds) is { } gradient)
                {
                    return gradient;
                }

                var fallback = close >= 0 ? value[(close + 1)..].Trim() : string.Empty;
                return fallback.Length > 0 ? Paint(fallback, style, opacity, userBounds) : null;
            }

            if (value == "currentColor")
            {
                value = style.GetValueOrDefault("color") ?? "black";
            }

            return Color(value) is { } color ? new SolidPaint(WithOpacity(color, opacity)) : null;
        }

        private GradientPaint? Gradient(XElement server, double opacity, Rect2 userBounds)
        {
            var chain = new List<XElement>();
            for (var current = server; current is not null && chain.Count < 8 && !chain.Contains(current);)
            {
                chain.Add(current);
                var href = Href(current);
                current = href is not null && href.StartsWith('#') ? _ids.GetValueOrDefault(href[1..]) : null;
            }

            string? Attr(string name) => chain.Select(e => e.Attribute(name)?.Value).FirstOrDefault(v => v is not null);
            var stopsSource = chain.FirstOrDefault(e => e.Elements().Any(s => s.Name.LocalName == "stop"));
            if (stopsSource is null)
            {
                return null;
            }

            var stops = new List<GradientStop>();
            foreach (var stop in stopsSource.Elements().Where(s => s.Name.LocalName == "stop"))
            {
                var own = Own(stop);
                var offset = own.GetValueOrDefault("offset") is { } o ? Fraction(o) ?? 0 : 0;
                var color = Color(own.GetValueOrDefault("stop-color") ?? "black") ?? RgbaColor.Black;
                var stopOpacity = Number(own.GetValueOrDefault("stop-opacity")) ?? 1;
                stops.Add(new GradientStop(Math.Clamp(Math.Max(offset, stops.Count > 0 ? stops[^1].Offset : 0), 0, 1), WithOpacity(color, stopOpacity * opacity)));
            }

            var userSpace = Attr("gradientUnits") == "userSpaceOnUse";
            var gradientTransform = ParseTransform(Attr("gradientTransform"));
            Point2 ToBox(double x, double y)
            {
                var p = gradientTransform.Transform(new Point2(x, y));
                return userSpace
                    ? new Point2((p.X - userBounds.X) / Math.Max(userBounds.Width, 1e-9), (p.Y - userBounds.Y) / Math.Max(userBounds.Height, 1e-9))
                    : p;
            }

            double Coordinate(string name, double fallback) => Attr(name) is { } v ? (userSpace ? Length(v) : Fraction(v)) ?? fallback : fallback;
            if (server.Name.LocalName == "linearGradient")
            {
                var start = ToBox(Coordinate("x1", 0), Coordinate("y1", 0));
                var end = ToBox(Coordinate("x2", userSpace ? userBounds.Right : 1), Coordinate("y2", 0));
                if (!userSpace && Attr("y1") is null && Attr("y2") is null && Attr("x1") is null && Attr("x2") is null)
                {
                    start = ToBox(0, 0);
                    end = ToBox(1, 0);
                }

                return new LinearGradientPaint(start, end, stops);
            }

            var center = ToBox(Coordinate("cx", userSpace ? userBounds.CenterX : 0.5), Coordinate("cy", userSpace ? userBounds.CenterY : 0.5));
            var radius = Coordinate("r", 0.5) * gradientTransform.UniformScale;
            if (userSpace)
            {
                radius /= Math.Max(Math.Max(userBounds.Width, userBounds.Height), 1e-9);
            }

            return new RadialGradientPaint(center, radius, stops);
        }

        private static RgbaColor WithOpacity(RgbaColor color, double opacity) =>
            color with { A = (byte)Math.Round(color.A * Math.Clamp(opacity, 0, 1)) };
    }

    // ---- Values ------------------------------------------------------------------------------------------------

    /// <summary>Parses an SVG color (#rgb, #rrggbb, #rrggbbaa, rgb(), rgba(), named). Null for none/unknown.</summary>
    public static RgbaColor? Color(string value)
    {
        value = value.Trim();
        if (value.Length == 0 || value is "none" or "transparent")
        {
            return value == "transparent" ? RgbaColor.Transparent : null;
        }

        if (value.StartsWith('#'))
        {
            var hex = value[1..];
            if (hex.Length is 3 or 4)
            {
                hex = string.Concat(hex.Select(c => new string(c, 2)));
            }

            return hex.Length is 6 or 8 && hex.All(char.IsAsciiHexDigit) ? RgbaColor.FromHex(hex) : null;
        }

        if (value.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
        {
            var open = value.IndexOf('(', StringComparison.Ordinal);
            var close = value.IndexOf(')', StringComparison.Ordinal);
            if (open < 0 || close < open)
            {
                return null;
            }

            var parts = value[(open + 1)..close].Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
            {
                return null;
            }

            byte Channel(string p) => (byte)Math.Round(Math.Clamp(p.EndsWith('%') ? (Number(p[..^1]) ?? 0) * 255 / 100 : Number(p) ?? 0, 0, 255), MidpointRounding.AwayFromZero);
            var alpha = parts.Length > 3 ? Fraction(parts[3]) ?? 1 : 1;
            return new RgbaColor(Channel(parts[0]), Channel(parts[1]), Channel(parts[2]), (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255));
        }

        var named = System.Drawing.Color.FromName(value);
        return named.IsKnownColor && !named.IsSystemColor ? new RgbaColor(named.R, named.G, named.B, named.A) : null;
    }

    /// <summary>"0.5" or "50%" → 0.5.</summary>
    public static double? Fraction(string value) =>
        value.Trim().EndsWith('%') ? Number(value.Trim()[..^1]) / 100 : Number(value);

    public static double? Number(string? value) =>
        double.TryParse(value?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;

    /// <summary>A length in document units: px and pt are one unit, the rest convert from points.</summary>
    public static double? Length(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var match = LengthPattern().Match(value.Trim());
        if (!match.Success || Number(match.Groups[1].Value) is not { } number)
        {
            return null;
        }

        return match.Groups[2].Value.ToLowerInvariant() switch
        {
            "" or "px" or "pt" => number,
            "pc" => number * 12,
            "in" => number * 72,
            "mm" => number * 72 / 25.4,
            "cm" => number * 72 / 2.54,
            "em" => number * 16,
            "ex" => number * 8,
            _ => null,
        };
    }

    public static List<double> Numbers(string? value) =>
        value is null ? [] : NumberPattern().Matches(value).Select(m => Number(m.Value)).OfType<double>().ToList();

    /// <summary>Parses an SVG transform list into one matrix (the rightmost item applies first).</summary>
    public static Matrix2D ParseTransform(string? value)
    {
        var total = Matrix2D.Identity;
        if (string.IsNullOrWhiteSpace(value))
        {
            return total;
        }

        foreach (Match item in TransformPattern().Matches(value))
        {
            var a = Numbers(item.Groups[2].Value);
            double At(int i, double fallback = 0) => i < a.Count ? a[i] : fallback;
            var m = item.Groups[1].Value switch
            {
                "matrix" when a.Count == 6 => new Matrix2D(a[0], a[1], a[2], a[3], a[4], a[5]),
                "translate" => Matrix2D.Translation(At(0), At(1)),
                "scale" => Matrix2D.Scale(At(0, 1), At(1, At(0, 1))),
                "rotate" => Matrix2D.Rotation(At(0), new Point2(At(1), At(2))),
                "skewX" => new Matrix2D(1, 0, Math.Tan(At(0) * Math.PI / 180), 1, 0, 0),
                "skewY" => new Matrix2D(1, Math.Tan(At(0) * Math.PI / 180), 0, 1, 0, 0),
                _ => Matrix2D.Identity,
            };
            total = m * total;
        }

        return total;
    }

    [GeneratedRegex(@"([a-zA-Z]+)\s*\(([^)]*)\)")]
    private static partial Regex TransformPattern();

    [GeneratedRegex(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^([-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?)\s*([a-zA-Z%]*)$")]
    private static partial Regex LengthPattern();

    [GeneratedRegex(@"([^{}]+)\{([^}]*)\}")]
    private static partial Regex CssRule();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CssComment();

    [GeneratedRegex(@"^(\*|#[\w-]+|[a-zA-Z][\w-]*|[a-zA-Z]*(\.[\w-]+)+)$")]
    private static partial Regex SimpleSelector();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
