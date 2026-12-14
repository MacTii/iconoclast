namespace Iconoclast.Infrastructure.Android.Icons;

// Framework attribute ids (android.R.attr) used while resolving icons. The ids are stable public
// API, verified against framework-res.apk; the names back them up for XML whose resource map is
// missing an entry.
internal readonly record struct AndroidAttr(uint Id, string Name)
{
    public static readonly AndroidAttr Label = new(0x01010001, "label");
    public static readonly AndroidAttr Icon = new(0x01010002, "icon");
    public static readonly AndroidAttr RoundIcon = new(0x0101052C, "roundIcon");
    public static readonly AndroidAttr NameAttribute = new(0x01010003, "name");
    public static readonly AndroidAttr VersionName = new(0x0101021C, "versionName");
    public static readonly AndroidAttr Drawable = new(0x01010199, "drawable");
    public static readonly AndroidAttr Color = new(0x010101A5, "color");
    public static readonly AndroidAttr Src = new(0x01010119, "src");

    public static readonly AndroidAttr Inset = new(0x010104B5, "inset");
    public static readonly AndroidAttr InsetLeft = new(0x010101B7, "insetLeft");
    public static readonly AndroidAttr InsetRight = new(0x010101B8, "insetRight");
    public static readonly AndroidAttr InsetTop = new(0x010101B9, "insetTop");
    public static readonly AndroidAttr InsetBottom = new(0x010101BA, "insetBottom");

    public static readonly AndroidAttr ViewportWidth = new(0x01010402, "viewportWidth");
    public static readonly AndroidAttr ViewportHeight = new(0x01010403, "viewportHeight");
    public static readonly AndroidAttr Alpha = new(0x0101031F, "alpha");
    public static readonly AndroidAttr PathData = new(0x01010405, "pathData");
    public static readonly AndroidAttr FillColor = new(0x01010404, "fillColor");
    public static readonly AndroidAttr StrokeColor = new(0x01010406, "strokeColor");
    public static readonly AndroidAttr StrokeWidth = new(0x01010407, "strokeWidth");
    public static readonly AndroidAttr FillAlpha = new(0x010104CC, "fillAlpha");
    public static readonly AndroidAttr StrokeAlpha = new(0x010104CB, "strokeAlpha");
    public static readonly AndroidAttr FillType = new(0x0101051E, "fillType");

    public static readonly AndroidAttr Rotation = new(0x01010326, "rotation");
    public static readonly AndroidAttr PivotX = new(0x010101B5, "pivotX");
    public static readonly AndroidAttr PivotY = new(0x010101B6, "pivotY");
    public static readonly AndroidAttr ScaleX = new(0x01010324, "scaleX");
    public static readonly AndroidAttr ScaleY = new(0x01010325, "scaleY");
    public static readonly AndroidAttr TranslateX = new(0x0101045A, "translateX");
    public static readonly AndroidAttr TranslateY = new(0x0101045B, "translateY");

    public static readonly AndroidAttr Type = new(0x010101A1, "type");
    public static readonly AndroidAttr StartColor = new(0x0101019D, "startColor");
    public static readonly AndroidAttr CenterColor = new(0x0101020B, "centerColor");
    public static readonly AndroidAttr EndColor = new(0x0101019E, "endColor");
    public static readonly AndroidAttr StartX = new(0x01010510, "startX");
    public static readonly AndroidAttr StartY = new(0x01010511, "startY");
    public static readonly AndroidAttr EndX = new(0x01010512, "endX");
    public static readonly AndroidAttr EndY = new(0x01010513, "endY");
    public static readonly AndroidAttr CenterX = new(0x010101A2, "centerX");
    public static readonly AndroidAttr CenterY = new(0x010101A3, "centerY");
    public static readonly AndroidAttr GradientRadius = new(0x010101A4, "gradientRadius");
    public static readonly AndroidAttr Offset = new(0x01010514, "offset");
}
