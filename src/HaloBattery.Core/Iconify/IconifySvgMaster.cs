using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using HaloBattery.Core.Rendering;
using SkiaSharp;
using Svg.Skia;

namespace HaloBattery.Core.Iconify;

// A source-only static SVG allowlist. No images, CSS, href, fonts, scripts,
// filters or native resource resolver ever reach Svg.Skia.
internal static class IconifySvgMaster
{
    private const int Size = 1024;
    private static readonly HashSet<string> Tags = ["svg", "g", "path", "rect", "circle", "ellipse", "line", "polyline", "polygon"];
    private static readonly HashSet<string> Attrs = ["id", "viewBox", "width", "height", "version", "preserveAspectRatio", "transform", "fill", "stroke", "color", "fill-rule", "clip-rule", "opacity", "fill-opacity", "stroke-opacity", "stroke-width", "stroke-linecap", "stroke-linejoin", "stroke-miterlimit", "stroke-dasharray", "stroke-dashoffset", "d", "points", "x", "y", "x1", "x2", "y1", "y2", "cx", "cy", "r", "rx", "ry"];
    private static readonly Regex Numbers = new(@"[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?", RegexOptions.CultureInvariant);
    internal static VerifiedPreviewGlyphData Prepare(string markup)
    {
        try { return PrepareCore(markup); }
        catch (CatalogFailure) { throw; }
        catch (Exception e) when (e is XmlException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        { throw Fail("SVG artwork could not be rasterized: " + e.Message); }
    }
    private static VerifiedPreviewGlyphData PrepareCore(string markup)
    {
        var validated=Validate(markup);var root=validated.Root;var box=validated.Bounds;string mode=validated.Mode;
        // Conservative bounds first, measured alpha bounds second, then normalized ink.
        float extent = Math.Max(box.Width, box.Height) * 1.04f;
        var viewport = new SKRect(box.MidX - extent / 2, box.MidY - extent / 2, box.MidX + extent / 2, box.MidY + extent / 2);
        using var first = Raster(root, viewport, "#000000", mode == "monochrome");
        var ink = InkBounds(first); float pad = 4 * extent / Size;
        var tight = new SKRect(viewport.Left + ink.Left * extent / Size - pad, viewport.Top + ink.Top * extent / Size - pad,
            viewport.Left + ink.Right * extent / Size + pad, viewport.Top + ink.Bottom * extent / Size + pad);
        extent = Math.Max(tight.Width, tight.Height) * 1.04f;
        tight = new(tight.MidX - extent / 2, tight.MidY - extent / 2, tight.MidX + extent / 2, tight.MidY + extent / 2);
        using var black = Raster(root, tight, "#000000", mode == "monochrome");
        var b = InkBounds(black); var geometry = Fit(black, b);
        using var normalized = Normalize(black, b, geometry);
        byte[] png;
        if (mode == "monochrome")
        {
            using var gray = new SKBitmap(new SKImageInfo(Size, Size, SKColorType.Gray8, SKAlphaType.Opaque));
            byte[] alpha = new byte[Size * Size]; for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) alpha[y * Size + x] = normalized.GetPixel(x, y).Alpha;
            System.Runtime.InteropServices.Marshal.Copy(alpha, 0, gray.GetPixels(), alpha.Length);
            png = Encode(gray);
        }
        else if (mode == "mixed")
        {
            using var white = Raster(root, tight, "#ffffff", false);
            // Theme changes may change RGB only, never coverage/placement.
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++)
                if (white.GetPixel(x, y).Alpha != black.GetPixel(x, y).Alpha) throw Fail("Mixed theme coverage changed.");
            using var light = Normalize(white, b, geometry);
            using var paired = new SKBitmap(new SKImageInfo(Size * 2, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var c = new SKCanvas(paired)) { c.Clear(SKColors.Transparent); c.DrawBitmap(normalized, new SKRect(0, 0, Size, Size), new SKSamplingOptions(SKFilterMode.Nearest)); c.DrawBitmap(light, new SKRect(Size, 0, Size * 2, Size), new SKSamplingOptions(SKFilterMode.Nearest)); }
            png = Encode(paired);
        }
        else png = Encode(normalized);
        SettingsPreviewRenderer.ValidateCustomMaster(png, mode, "direct2d-static-centre-v3");
        return new(png, mode, RendererRevision: "direct2d-static-centre-v3");


    }
    private sealed record ValidatedSvg(XElement Root,SKRect Bounds,string Mode);
    private static ValidatedSvg Validate(string markup)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(markup) > 262144) throw Fail("SVG exceeds source budget.");
        using var reader = XmlReader.Create(new StringReader(markup), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 262144 });
        var root = XDocument.Load(reader).Root ?? throw Fail("Missing SVG.");
        if (root.Name.LocalName != "svg") throw Fail("Missing SVG root.");
        int nodes = 0, commands = 0; var paints = new HashSet<string>(StringComparer.Ordinal); SKRect? bounds = null;
        Visit(root, 0, SKMatrix.Identity, new Dictionary<string, string>(StringComparer.Ordinal) { ["fill"] = "#000000", ["stroke"] = "none", ["color"] = "currentColor", ["stroke-width"] = "1", ["stroke-miterlimit"] = "4" }, 1);
        if (bounds is not { } box || box.Width <= 0 || box.Height <= 0) throw Fail("Empty SVG artwork.");
        bool theme = paints.Contains("currentColor"), fixedPaint = paints.Any(p => p != "currentColor");
        string mode = theme && fixedPaint ? "mixed" : fixedPaint ? "color" : "monochrome";
        return new(root,box,mode);

        void Visit(XElement node, int depth, SKMatrix parent, Dictionary<string, string> inherited, double opacity)
        {
            string tag = node.Name.LocalName;
            if (++nodes > 1024 || depth > 24 || depth > 0 && tag == "svg" || !Tags.Contains(tag) || node.Name.NamespaceName is not ("" or "http://www.w3.org/2000/svg")) throw Fail("Unsupported SVG element.");
            var style = new Dictionary<string, string>(inherited, StringComparer.Ordinal);
            foreach (var a in node.Attributes())
            {
                string key = a.Name.LocalName, value = a.Value;
                if (a.IsNamespaceDeclaration) { if (value != "http://www.w3.org/2000/svg") throw Fail("Unsupported SVG namespace."); continue; }
                if (a.Name.NamespaceName.Length != 0 || !Attrs.Contains(key) || value.Contains("url", StringComparison.OrdinalIgnoreCase) || value.Length > 262144) throw Fail("Unsupported SVG attribute.");
                if (key is "fill" or "stroke" or "color") { if (value != "none" && value != "currentColor" && value != "inherit" && (!SKColor.TryParse(value, out var paint) || paint.Alpha != 255)) throw Fail("Unsupported SVG paint."); if (value != "inherit") style[key] = value; }
                else if (key == "opacity") { double o = One(value); if (o is < 0 or > 1) throw Fail("Invalid SVG opacity."); opacity *= o; }
                else if (key is "fill-opacity" or "stroke-opacity") { double o = One(value); if (o is < 0 or > 1) throw Fail("Invalid SVG opacity."); style[key] = value; }
                else if (key is "stroke-width" or "stroke-miterlimit") { double n = One(value); if (n < 0 || n > (key == "stroke-width" ? 4096 : 64)) throw Fail("Invalid SVG stroke."); style[key] = value; }
                else if (key == "d") { if (!Regex.IsMatch(value, @"^[MmLlHhVvCcSsQqTtAaZz0-9eE+,.\s-]*$", RegexOptions.CultureInvariant) || (commands += value.Count(char.IsLetter)) > 8192) throw Fail("Invalid SVG path."); var values = Numbers.Matches(value); if (values.Count > 65536) throw Fail("SVG path coordinate budget."); foreach (Match number in values) _ = One(number.Value); }
                else if (key is "points" or "stroke-dasharray") { if (value != "none") { var ns = NumericList(value); if ((commands += ns.Length / 2) > 8192 || ns.Length > (key == "points" ? 16384 : 64)) throw Fail("SVG coordinate budget."); } }
                else if (key is "x" or "y" or "x1" or "y1" or "x2" or "y2" or "cx" or "cy" or "r" or "rx" or "ry" or "width" or "height" or "stroke-dashoffset") _ = One(value);
                else if (key == "viewBox") { if (NumericList(value).Length != 4) throw Fail("Invalid viewBox."); }
                else if (key is "fill-rule" or "clip-rule") { if (value is not ("nonzero" or "evenodd")) throw Fail("Unsupported fill rule."); }
                else if (key == "stroke-linecap") { if (value is not ("butt" or "round" or "square")) throw Fail("Unsupported cap."); }
                else if (key == "stroke-linejoin") { if (value is not ("miter" or "round" or "bevel")) throw Fail("Unsupported join."); }
                else if (key == "preserveAspectRatio") { if (!Regex.IsMatch(value, @"^(none|x(Min|Mid|Max)Y(Min|Mid|Max)( (meet|slice))?)$", RegexOptions.CultureInvariant)) throw Fail("Unsupported aspect ratio."); }
            }
            string color = style.GetValueOrDefault("color", "currentColor");
            if (color == "currentColor") color = inherited.GetValueOrDefault("color", "currentColor");
            style["color"] = color;
            var matrix = SKMatrix.Concat(parent, Transform(node.Attribute("transform")?.Value ?? ""));
            if (tag is not ("svg" or "g"))
            {
                if (node.HasElements) throw Fail("Shape children are unsupported.");
                string fill = style.GetValueOrDefault("fill", "#000000"), stroke = style.GetValueOrDefault("stroke", "none");
                if (fill == "currentColor") fill = color; if (stroke == "currentColor") stroke = color;
                node.SetAttributeValue("fill", fill); node.SetAttributeValue("stroke", stroke);
                bool inkFill = tag != "line" && fill != "none" && Number(style, "fill-opacity", 1) > 0;
                bool inkStroke = stroke != "none" && Number(style, "stroke-opacity", 1) > 0 && Number(style, "stroke-width", 1) > 0;
                if (opacity > 0 && (inkFill || inkStroke))
                {
                    if (inkFill) paints.Add(fill); if (inkStroke) paints.Add(stroke);
                    SKRect local = ShapeBounds(node, tag);
                    if (inkStroke) { float expand = (float)(Number(style, "stroke-width", 1) / 2 * Math.Max(Number(style, "stroke-miterlimit", 4), Math.Sqrt(2))); local.Inflate(expand, expand); }
                    local = matrix.MapRect(local);
                    if (!float.IsFinite(local.Left) || !float.IsFinite(local.Top) || !float.IsFinite(local.Right) || !float.IsFinite(local.Bottom) || new[] { local.Left, local.Top, local.Right, local.Bottom }.Any(v => Math.Abs(v) > 1000000)) throw Fail("Painted bounds exceed SVG budget.");
                    if (local.Width > 0 && local.Height > 0) bounds = bounds is { } old ? new(Math.Min(old.Left, local.Left), Math.Min(old.Top, local.Top), Math.Max(old.Right, local.Right), Math.Max(old.Bottom, local.Bottom)) : local;
                }
            }
            foreach (var child in node.Elements()) Visit(child, depth + 1, matrix, style, opacity);
        }
    }

    internal sealed record GalleryGlyph(byte[]? Png,bool Builtin,int WorkSize);
    // Same parsed allowlist and painted bounds as selection, at a bounded4x gallery surface.
    // This representation is never a selected asset or an authority for Apply.
    internal static GalleryGlyph Gallery(string markup,int size,bool light,bool active,bool classic,string? builtin=null)
    {
        if(size is <8 or >192)throw Fail("Invalid gallery size.");
        try
        {
            var value=Validate(markup);int work=Math.Clamp(size*4,32,768);
            float extent=Math.Max(value.Bounds.Width,value.Bounds.Height)*1.04f;
            var view=new SKRect(value.Bounds.MidX-extent/2,value.Bounds.MidY-extent/2,value.Bounds.MidX+extent/2,value.Bounds.MidY+extent/2);
            using var first=Raster(value.Root,view,"#000000",value.Mode=="monochrome",work);
            var ink=InkBounds(first);float pad=4*extent/Size;
            var tight=new SKRect(view.Left+ink.Left*extent/work-pad,view.Top+ink.Top*extent/work-pad,view.Left+ink.Right*extent/work+pad,view.Top+ink.Bottom*extent/work+pad);
            extent=Math.Max(tight.Width,tight.Height)*1.04f;tight=new(tight.MidX-extent/2,tight.MidY-extent/2,tight.MidX+extent/2,tight.MidY+extent/2);
            using var raster=Raster(value.Root,tight,light?"#000000":"#ffffff",value.Mode=="monochrome",work);
            var bounds=InkBounds(raster);var fit=Fit(raster,bounds,work);using var normalized=Normalize(raster,bounds,fit,work);
            if(builtin is not null&&value.Mode=="monochrome")return new(null,true,work);
            using var small=new SKBitmap(new SKImageInfo(size,size,SKColorType.Rgba8888,SKAlphaType.Premul));
            using(var canvas=new SKCanvas(small)){canvas.Clear(SKColors.Transparent);canvas.DrawBitmap(normalized,new SKRect(0,0,size,size),new SKSamplingOptions(SKCubicResampler.Mitchell));}
            // Same opacity/neutral-ink policy as the frozen selected/Settings compositors.
            using var output=new SKBitmap(new SKImageInfo(size,size,SKColorType.Rgba8888,SKAlphaType.Unpremul));
            byte peak=0;for(int y=0;y<size;y++)for(int x=0;x<size;x++)peak=Math.Max(peak,small.GetPixel(x,y).Alpha);
            int l=size,t=size,r=0,b=0;byte threshold=(byte)Math.Max(1,Math.Round(peak/8d));
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)if(small.GetPixel(x,y).Alpha>=threshold){l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x+1);b=Math.Max(b,y+1);}
            double inset=classic&&r>l?1-Math.Min(.5*size/16,Math.Max(r-l,b-t)/2d)/Math.Max(r-l,b-t):1;
            using var insetBitmap=new SKBitmap(new SKImageInfo(size,size,SKColorType.Rgba8888,SKAlphaType.Premul));
            using(var canvas=new SKCanvas(insetBitmap)){canvas.Clear(SKColors.Transparent);float margin=(float)(size*(1-inset)/2);canvas.DrawBitmap(small,new SKRect(margin,margin,size-margin,size-margin),new SKSamplingOptions(SKCubicResampler.Mitchell));}
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                var color=insetBitmap.GetPixel(x,y);double alpha=active?255:110;
                if(Math.Pow(x+.5-size/2d,2)+Math.Pow(y+.5-size/2d,2)>Math.Pow(5.9/16*size,2))color=color.WithAlpha(0);
                byte opacity=(byte)Math.Round(color.Alpha*alpha/255*(value.Mode=="monochrome"?230/255d:1));
                output.SetPixel(x,y,value.Mode=="monochrome"?new SKColor(light?(byte)0:(byte)255,light?(byte)0:(byte)255,light?(byte)0:(byte)255,opacity):color.WithAlpha(opacity));
            }
            return new(Encode(output),false,work);
        }
        catch(CatalogFailure){throw;}
        catch(Exception error)when(error is XmlException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException){throw Fail("SVG thumbnail could not be rasterized: "+error.Message);}
    }
    private static double Number(Dictionary<string, string> style, string key, double fallback) => style.TryGetValue(key, out string? v) ? One(v) : fallback;
    private static double One(string value)
    { if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n) || Math.Abs(n) > 1000000) throw Fail("Invalid SVG number."); return n; }
    private static double[] NumericList(string value)
    { string residue = Numbers.Replace(value, ""); if (residue.Any(c => c != ',' && !char.IsWhiteSpace(c))) throw Fail("Invalid SVG number list."); return Numbers.Matches(value).Select(m => One(m.Value)).ToArray(); }
    private static SKMatrix Transform(string value)
    {
        var result = SKMatrix.Identity; int consumed = 0;
        foreach (Match m in Regex.Matches(value, @"(matrix|translate|scale|rotate|skewX|skewY)\s*\(([^()]*)\)", RegexOptions.CultureInvariant))
        {
            if (value[consumed..m.Index].Any(c => c != ',' && !char.IsWhiteSpace(c))) throw Fail("Invalid SVG transform."); consumed = m.Index + m.Length;
            double[] n = NumericList(m.Groups[2].Value); SKMatrix next;
            switch (m.Groups[1].Value)
            {
                case "matrix" when n.Length == 6: next = new() { ScaleX = (float)n[0], SkewY = (float)n[1], SkewX = (float)n[2], ScaleY = (float)n[3], TransX = (float)n[4], TransY = (float)n[5], Persp2 = 1 }; break;
                case "translate" when n.Length is 1 or 2: next = SKMatrix.CreateTranslation((float)n[0], n.Length == 2 ? (float)n[1] : 0); break;
                case "scale" when n.Length is 1 or 2: next = SKMatrix.CreateScale((float)n[0], (float)(n.Length == 2 ? n[1] : n[0])); break;
                case "rotate" when n.Length is 1 or 3: next = n.Length == 1 ? SKMatrix.CreateRotationDegrees((float)n[0]) : SKMatrix.CreateRotationDegrees((float)n[0], (float)n[1], (float)n[2]); break;
                case "skewX" when n.Length == 1: next = new() { ScaleX = 1, ScaleY = 1, SkewX = (float)Math.Tan(n[0] * Math.PI / 180), Persp2 = 1 }; break;
                case "skewY" when n.Length == 1: next = new() { ScaleX = 1, ScaleY = 1, SkewY = (float)Math.Tan(n[0] * Math.PI / 180), Persp2 = 1 }; break;
                default: throw Fail("Unsupported SVG transform.");
            }
            result = SKMatrix.Concat(result, next);
        }
        if (value[consumed..].Any(c => c != ',' && !char.IsWhiteSpace(c))) throw Fail("Invalid SVG transform."); return result;
    }
    private static SKRect ShapeBounds(XElement n, string tag)
    {
        float V(string key, double d = 0) => (float)(n.Attribute(key) is { } a ? One(a.Value) : d);
        if (tag == "path") { using var p = SKPath.ParseSvgPathData(n.Attribute("d")?.Value ?? "") ?? throw Fail("Invalid path."); return p.Bounds; }
        if (tag is "polyline" or "polygon") { var v = NumericList(n.Attribute("points")?.Value ?? ""); if (v.Length < 4 || v.Length % 2 != 0) throw Fail("Invalid points."); return new((float)v.Where((_, i) => i % 2 == 0).Min(), (float)v.Where((_, i) => i % 2 == 1).Min(), (float)v.Where((_, i) => i % 2 == 0).Max(), (float)v.Where((_, i) => i % 2 == 1).Max()); }
        if (tag == "rect") { if (V("width") < 0 || V("height") < 0) throw Fail("Negative rect size."); return new(V("x"), V("y"), V("x") + V("width"), V("y") + V("height")); }
        if (tag == "line") return new(Math.Min(V("x1"), V("x2")), Math.Min(V("y1"), V("y2")), Math.Max(V("x1"), V("x2")), Math.Max(V("y1"), V("y2")));
        float rx = V(tag == "circle" ? "r" : "rx"), ry = tag == "circle" ? rx : V("ry"); if (rx < 0 || ry < 0) throw Fail("Negative ellipse radius."); return new(V("cx") - rx, V("cy") - ry, V("cx") + rx, V("cy") + ry);
    }
    private static SKBitmap Raster(XElement root, SKRect box, string ink, bool mono,int pixels=Size)
    {
        var copy = new XElement(root); copy.SetAttributeValue("viewBox", FormattableString.Invariant($"{box.Left} {box.Top} {box.Width} {box.Height}")); copy.SetAttributeValue("width", pixels); copy.SetAttributeValue("height", pixels);
        foreach (var node in copy.DescendantsAndSelf()) foreach (string key in new[] { "fill", "stroke", "color" })
            if (node.Attribute(key) is { } a && a.Value != "none" && (mono || a.Value == "currentColor")) a.Value = mono ? "#ffffff" : ink;
        using var svg = new SKSvg(); svg.FromSvg(copy.ToString(SaveOptions.DisableFormatting)); var picture = svg.Picture ?? throw Fail("SVG decode failed.");
        var bitmap = new SKBitmap(new SKImageInfo(pixels, pixels, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap); canvas.Clear(SKColors.Transparent); canvas.DrawPicture(picture); canvas.Flush(); return bitmap;
    }
    private static SKRectI InkBounds(SKBitmap b)
    {
        int l = b.Width, t = b.Height, r = 0, bottom = 0;
        for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (b.GetPixel(x, y).Alpha != 0) { l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x + 1); bottom = Math.Max(bottom, y + 1); }
        if (r == 0 || l == 0 || t == 0 || r >= b.Width || bottom >= b.Height) throw Fail("Empty or clipped artwork."); return new(l, t, r, bottom);
    }
    private static (int W, int H) Fit(SKBitmap b, SKRectI box,int pixels=Size)
    {
        double radius = 0, cx = box.Width / 2d, cy = box.Height / 2d;
        for (int y = box.Top; y < box.Bottom; y++) for (int x = box.Left; x < box.Right; x++) if (b.GetPixel(x, y).Alpha != 0)
            radius = Math.Max(radius, Math.Sqrt(Math.Pow(x - box.Left + .5 - cx, 2) + Math.Pow(y - box.Top + .5 - cy, 2)));
        double fit = Math.Min((pixels * 5.9 / 16 - 6d*pixels/Size) / Math.Max(radius, 1), (pixels * 11 / 16d - 6d*pixels/Size) / Math.Max(box.Width, box.Height));
        return (Math.Max(1, (int)Math.Round(box.Width * fit)), Math.Max(1, (int)Math.Round(box.Height * fit)));
    }
    private static SKBitmap Normalize(SKBitmap b, SKRectI box, (int W, int H) fit,int pixels=Size)
    {
        var output = new SKBitmap(new SKImageInfo(pixels, pixels, SKColorType.Rgba8888, SKAlphaType.Premul)); using var c = new SKCanvas(output); c.Clear(SKColors.Transparent);
        var dest = SKRect.Create((pixels - fit.W) / 2, (pixels - fit.H) / 2, fit.W, fit.H);
        c.DrawBitmap(b, new SKRect(box.Left, box.Top, box.Right, box.Bottom), dest, new SKSamplingOptions(SKCubicResampler.Mitchell)); c.Flush(); return output;
    }
    private static byte[] Encode(SKBitmap b) { using var image = SKImage.FromBitmap(b); using var data = image.Encode(SKEncodedImageFormat.Png, 100); return data.ToArray(); }
    private static CatalogFailure Fail(string message) => new("unsupported_svg", message);
}
