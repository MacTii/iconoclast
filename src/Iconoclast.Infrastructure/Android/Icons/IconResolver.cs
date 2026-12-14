namespace Iconoclast.Infrastructure.Android.Icons;

// An APK plus its parsed resource table. Split APKs each carry their own table whose file paths
// point inside that split, so the two always travel together.
internal sealed record ApkSource(IApkArchive Archive, ResourceTable Table);

// Resolves an app's launcher icon the way Android does: read the icon resource id from the
// manifest, look it up in resources.arsc, pick a configuration, and follow references and
// drawable XML (adaptive-icon, vector, inset, layer-list…) down to images, colours and paths.
// Works for apps whose resource files are renamed by optimizers (res/a1.png), which no
// file-name heuristic can handle.
internal sealed class IconResolver
{
    private const int MaxDepth = 8;

    // A raster below hdpi (72 px) looks blurry at our size, so a drawable XML alternative wins.
    private const ushort SharpRasterDensity = 240;

    // Public android.R.color constants that adaptive icons use as a background (Chrome uses
    // @android:color/white). framework-res's own table is ~20 MB — far too heavy to read per app.
    private static readonly Dictionary<uint, uint> FrameworkColors = new()
    {
        [0x0106000B] = 0xFFFFFFFF, // white
        [0x0106000C] = 0xFF000000, // black
        [0x0106000D] = 0x00000000  // transparent
    };

    private readonly IReadOnlyList<ApkSource> _sources;

    public IconResolver(IReadOnlyList<ApkSource> sources) => _sources = sources;

    public async Task<IconDrawable?> ResolveAppIconAsync(XmlNode manifest, CancellationToken ct = default)
    {
        // An app that points at the framework's default icon finds no entry in its own table and
        // resolves to null, leaving the placeholder. (The "android" package is the exception: its
        // own table *is* the framework's, so its icon resolves normally.)
        return ReferenceId(Manifest.LauncherAttribute(manifest, AndroidAttr.Icon)) is { } id
            ? await ResolveDrawableAsync(id, 0, ct)
            : null;
    }

    // Dynamic references (0x07) are shared-library ids; they resolve the same way for our purposes.
    internal static uint? ReferenceId(XmlAttribute? attr) =>
        attr is { Value.Type: ResValue.TypeReference or 0x07 } && attr.Value.Data != 0 ? attr.Value.Data : null;

    private async Task<IconDrawable?> ResolveDrawableAsync(uint id, int depth, CancellationToken ct)
    {
        if (depth > MaxDepth)
            return null;
        if (PickEntry(id) is not { } pick)
            return FrameworkColors.TryGetValue(id, out var frameworkColor) ? new ColorDrawable(frameworkColor) : null;

        var (source, entry) = pick;
        var value = entry.Value;
        if (value.IsColor)
            return new ColorDrawable(value.Argb);
        if (value.IsReference)
            return await ResolveDrawableAsync(value.Data, depth + 1, ct);

        // Optimizers shorten paths to e.g. "res/Qt" with no extension, so the file's content,
        // not its name, decides whether it is an image or a drawable XML.
        if (source.Table.GetString(value) is not { } path || IsNinePatch(path) ||
            await source.Archive.ReadAsync(path, ct) is not { } bytes)
            return null;
        if (IsImage(bytes))
            return new RasterDrawable(bytes);
        return BinaryXml.Parse(bytes) is { } root ? await FromElementAsync(root, depth + 1, ct) : null;
    }

    private static bool IsImage(byte[] data) =>
        (data.Length >= 8 && data[0] == 0x89 && data[1] == (byte)'P' && data[2] == (byte)'N' && data[3] == (byte)'G') ||
        (data.Length >= 12 && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
         data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P') ||
        (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF);

    // Chooses which configuration of a resource to use: the densest raster when it is sharp
    // enough, otherwise the newest drawable XML (e.g. mipmap-anydpi-v26 adaptive icons).
    private (ApkSource Source, ResourceEntry Entry)? PickEntry(uint id)
    {
        var candidates = _sources
            .SelectMany(s => s.Table.Lookup(id).Select(e => (Source: s, Entry: e)))
            .ToList();
        if (candidates.Count == 0)
            return null;

        var rasters = candidates
            .Where(c => c.Source.Table.GetString(c.Entry.Value) is { } p && LooksRaster(p, c.Entry.Density))
            .OrderByDescending(c => RasterScore(c.Entry.Density))
            .ToList();
        var others = candidates.Except(rasters)
            .OrderByDescending(c => c.Entry.SdkVersion)
            .ThenByDescending(c => c.Entry.Density == ResourceTable.DensityAny)
            .ToList();

        if (rasters.Count > 0 && (others.Count == 0 || RasterScore(rasters[0].Entry.Density) >= SharpRasterDensity))
            return rasters[0];
        return others.Count > 0 ? others[0] : rasters[0];
    }

    private static int RasterScore(ushort density) => density switch
    {
        0 => 160,                                           // unqualified = mdpi
        ResourceTable.DensityNone or ResourceTable.DensityAny => 480,
        _ => density
    };

    // Used only to rank configurations; the bytes are sniffed when read. A shortened path has no
    // extension, but a density-qualified one is a raster in practice.
    private static bool LooksRaster(string path, ushort density)
    {
        if (IsNinePatch(path))
            return false;
        var file = path[(path.LastIndexOf('/') + 1)..];
        if (!file.Contains('.'))
            return density is not 0 and not ResourceTable.DensityAny;
        return file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
               file.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
               file.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
    }

    // Nine-patches carry stretch markers in their border pixels and are never launcher icons.
    private static bool IsNinePatch(string path) => path.EndsWith(".9.png", StringComparison.OrdinalIgnoreCase);

    private async Task<IconDrawable?> FromElementAsync(XmlNode node, int depth, CancellationToken ct)
    {
        switch (node.Name)
        {
            case "adaptive-icon":
                var background = await LayerAsync(node.Children.FirstOrDefault(c => c.Name == "background"), depth, ct);
                var foreground = await LayerAsync(node.Children.FirstOrDefault(c => c.Name == "foreground"), depth, ct);
                return background is null && foreground is null ? null : new AdaptiveDrawable(background, foreground);

            case "vector":
                return await BuildVectorAsync(node, ct);

            case "inset":
                var inner = await DrawableOfAsync(node, AndroidAttr.Drawable, depth, ct);
                if (inner is null)
                    return null;
                var all = Fraction(node.Attr(AndroidAttr.Inset));
                return new InsetDrawable(inner,
                    Fraction(node.Attr(AndroidAttr.InsetLeft)) ?? all ?? 0,
                    Fraction(node.Attr(AndroidAttr.InsetTop)) ?? all ?? 0,
                    Fraction(node.Attr(AndroidAttr.InsetRight)) ?? all ?? 0,
                    Fraction(node.Attr(AndroidAttr.InsetBottom)) ?? all ?? 0);

            case "bitmap":
                return ReferenceId(node.Attr(AndroidAttr.Src)) is { } src ? await ResolveDrawableAsync(src, depth + 1, ct) : null;

            case "layer-list":
                var layers = new List<IconDrawable>();
                foreach (var item in node.Children.Where(c => c.Name == "item"))
                    if (await DrawableOfAsync(item, AndroidAttr.Drawable, depth, ct) is { } layer)
                        layers.Add(layer);
                return layers.Count > 0 ? new LayerListDrawable(layers) : null;

            case "selector":
                // A state list's last item is conventionally the default (stateless) one.
                return node.Children.LastOrDefault(c => c.Name == "item") is { } fallback
                    ? await DrawableOfAsync(fallback, AndroidAttr.Drawable, depth, ct)
                    : null;

            case "color":
                return await ColorOfAsync(node.Attr(AndroidAttr.Color), ct) is { } color ? new ColorDrawable(color) : null;

            case "shape":
                // Only the fill matters at icon size; corners and strokes are ignored.
                return node.Children.FirstOrDefault(c => c.Name == "solid") is { } solid &&
                       await ColorOfAsync(solid.Attr(AndroidAttr.Color), ct) is { } fill
                    ? new ColorDrawable(fill)
                    : null;

            default:
                return null;
        }
    }

    private Task<IconDrawable?> LayerAsync(XmlNode? layer, int depth, CancellationToken ct) =>
        layer is null ? Task.FromResult<IconDrawable?>(null) : DrawableOfAsync(layer, AndroidAttr.Drawable, depth, ct);

    // A drawable is given either as an attribute (reference or literal colour) or as an inline
    // child element — aapt moves `<aapt:attr>` blocks into separate files, but inline children stay.
    private async Task<IconDrawable?> DrawableOfAsync(XmlNode node, AndroidAttr attr, int depth, CancellationToken ct)
    {
        if (node.Attr(attr) is { } a)
        {
            if (a.Value.IsColor)
                return new ColorDrawable(a.Value.Argb);
            if (ReferenceId(a) is { } id)
                return await ResolveDrawableAsync(id, depth + 1, ct);
        }

        return node.FirstChild is { } child ? await FromElementAsync(child, depth + 1, ct) : null;
    }

    // Inset values are fractions ("16.7%") or dimensions in dp; a dp inset is taken relative to the
    // 108dp adaptive layer, the only place launcher icons use insets.
    private static float? Fraction(XmlAttribute? attr) => attr?.Value.Type switch
    {
        ResValue.TypeFraction => attr.Value.AsFloat(),
        ResValue.TypeDimension => attr.Value.AsFloat() / 108f,
        ResValue.TypeFloat => attr.Value.AsFloat(),
        _ => null
    };

    private async Task<IconDrawable?> BuildVectorAsync(XmlNode vector, CancellationToken ct)
    {
        var children = await BuildVectorChildrenAsync(vector, ct);
        return children.Count == 0
            ? null
            : new VectorDrawable(
                vector.Float(AndroidAttr.ViewportWidth, 24f),
                vector.Float(AndroidAttr.ViewportHeight, 24f),
                vector.Float(AndroidAttr.Alpha, 1f),
                children);
    }

    private async Task<List<VectorNode>> BuildVectorChildrenAsync(XmlNode parent, CancellationToken ct)
    {
        var nodes = new List<VectorNode>();
        foreach (var child in parent.Children)
        {
            switch (child.Name)
            {
                case "group":
                    nodes.Add(new VectorGroup(
                        child.Float(AndroidAttr.TranslateX), child.Float(AndroidAttr.TranslateY),
                        child.Float(AndroidAttr.ScaleX, 1f), child.Float(AndroidAttr.ScaleY, 1f),
                        child.Float(AndroidAttr.Rotation),
                        child.Float(AndroidAttr.PivotX), child.Float(AndroidAttr.PivotY),
                        await BuildVectorChildrenAsync(child, ct)));
                    break;

                case "clip-path" when StringOf(child.Attr(AndroidAttr.PathData)) is { } clip:
                    nodes.Add(new VectorClip(clip));
                    break;

                case "path" when StringOf(child.Attr(AndroidAttr.PathData)) is { } data:
                    nodes.Add(new VectorPath(
                        data,
                        await FillOfAsync(child.Attr(AndroidAttr.FillColor), child.Float(AndroidAttr.FillAlpha, 1f), 0, ct),
                        await FillOfAsync(child.Attr(AndroidAttr.StrokeColor), child.Float(AndroidAttr.StrokeAlpha, 1f), 0, ct),
                        child.Float(AndroidAttr.StrokeWidth),
                        // android:fillType is an enum: nonZero = 0, evenOdd = 1.
                        child.Attr(AndroidAttr.FillType)?.Value.Data == 1));
                    break;
            }
        }

        return nodes;
    }

    // pathData is normally an inline string but may reference a string resource.
    private string? StringOf(XmlAttribute? attr)
    {
        if (attr?.RawValue is { Length: > 0 } raw)
            return raw;
        return ReferenceId(attr) is { } id && PickEntry(id) is { } pick
            ? pick.Source.Table.GetString(pick.Entry.Value)
            : null;
    }

    // A vector paint is a literal colour, a colour resource, a colour state list, or a gradient
    // file. Theme attributes (?attr/…) cannot be resolved without the app's theme and are skipped.
    private async Task<Fill?> FillOfAsync(XmlAttribute? attr, float alpha, int depth, CancellationToken ct)
    {
        if (attr is null || depth > MaxDepth)
            return null;
        if (attr.Value.IsColor)
            return Solid(attr.Value.Argb, alpha);
        if (FrameworkColorOf(attr) is { } framework)
            return Solid(framework, alpha);
        if (ReferenceId(attr) is not { } id || PickEntry(id) is not { } pick)
            return null;

        var value = pick.Entry.Value;
        if (value.IsColor)
            return Solid(value.Argb, alpha);
        if (value.IsReference)
            return await FillOfAsync(attr with { Value = value }, alpha, depth + 1, ct);

        if (pick.Source.Table.GetString(value) is not { } path || !path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
            await pick.Source.Archive.ReadAsync(path, ct) is not { } xml || BinaryXml.Parse(xml) is not { } root)
            return null;

        if (root.Name == "gradient")
            return await GradientAsync(root, alpha, ct);
        if (root.Name == "selector" && root.Children.LastOrDefault(c => c.Name == "item") is { } item &&
            await ColorOfAsync(item.Attr(AndroidAttr.Color), ct) is { } color)
            return Solid(color, alpha * item.Float(AndroidAttr.Alpha, 1f));
        return null;
    }

    private async Task<Fill?> GradientAsync(XmlNode gradient, float alpha, CancellationToken ct)
    {
        var colors = new List<uint>();
        var offsets = new List<float>();
        foreach (var item in gradient.Children.Where(c => c.Name == "item"))
        {
            if (await ColorOfAsync(item.Attr(AndroidAttr.Color), ct) is not { } c)
                continue;
            colors.Add(c);
            offsets.Add(item.Float(AndroidAttr.Offset));
        }

        // Without <item> stops a gradient is defined by its start/(center)/end colours.
        if (colors.Count == 0)
        {
            offsets.Clear();
            foreach (var attr in new[] { AndroidAttr.StartColor, AndroidAttr.CenterColor, AndroidAttr.EndColor })
                if (await ColorOfAsync(gradient.Attr(attr), ct) is { } c)
                    colors.Add(c);
        }

        if (colors.Count < 2)
            return colors.Count == 1 ? Solid(colors[0], alpha) : null;

        return new GradientFill(
            (int)(gradient.Attr(AndroidAttr.Type)?.Value.Data ?? 0),
            gradient.Float(AndroidAttr.StartX), gradient.Float(AndroidAttr.StartY),
            gradient.Float(AndroidAttr.EndX), gradient.Float(AndroidAttr.EndY),
            gradient.Float(AndroidAttr.CenterX), gradient.Float(AndroidAttr.CenterY),
            gradient.Float(AndroidAttr.GradientRadius),
            [.. colors],
            offsets.Count == colors.Count ? [.. offsets] : null,
            alpha);
    }

    private async Task<uint?> ColorOfAsync(XmlAttribute? attr, CancellationToken ct, int depth = 0)
    {
        if (attr is null || depth > MaxDepth)
            return null;
        if (attr.Value.IsColor)
            return attr.Value.Argb;
        if (FrameworkColorOf(attr) is { } framework)
            return framework;
        if (ReferenceId(attr) is not { } id || PickEntry(id) is not { } pick)
            return null;

        var value = pick.Entry.Value;
        if (value.IsColor)
            return value.Argb;
        if (value.IsReference)
            return await ColorOfAsync(attr with { Value = value }, ct, depth + 1);

        // A colour state list file: take its default (last) item.
        if (pick.Source.Table.GetString(value) is { } path && path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
            await pick.Source.Archive.ReadAsync(path, ct) is { } xml && BinaryXml.Parse(xml) is { Name: "selector" } list &&
            list.Children.LastOrDefault(c => c.Name == "item") is { } item)
            return await ColorOfAsync(item.Attr(AndroidAttr.Color), ct, depth + 1);

        return null;
    }

    private static uint? FrameworkColorOf(XmlAttribute attr) =>
        ReferenceId(attr) is { } id && FrameworkColors.TryGetValue(id, out var color) ? color : null;

    private static SolidFill Solid(uint argb, float alpha)
    {
        var a = (uint)Math.Clamp((argb >> 24) * alpha, 0, 255);
        return new SolidFill((a << 24) | (argb & 0x00FFFFFF));
    }
}
