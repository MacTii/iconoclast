namespace Iconoclast.Infrastructure.Android.Icons;

// Render-ready description of an app icon. IconResolver does all the (async, on-device) reading
// and produces this tree; IconRenderer then draws it with no I/O at all.
internal abstract record IconDrawable;

internal sealed record RasterDrawable(byte[] Bytes) : IconDrawable;

internal sealed record ColorDrawable(uint Argb) : IconDrawable;

internal sealed record InsetDrawable(IconDrawable Inner, float Left, float Top, float Right, float Bottom) : IconDrawable;

internal sealed record LayerListDrawable(IReadOnlyList<IconDrawable> Layers) : IconDrawable;

// API 26+ launcher icon: two 108dp layers of which launchers show the centre 72dp, masked.
internal sealed record AdaptiveDrawable(IconDrawable? Background, IconDrawable? Foreground) : IconDrawable;

internal sealed record VectorDrawable(float ViewportWidth, float ViewportHeight, float Alpha, IReadOnlyList<VectorNode> Children) : IconDrawable;

internal abstract record VectorNode;

internal sealed record VectorGroup(
    float TranslateX, float TranslateY, float ScaleX, float ScaleY, float Rotation, float PivotX, float PivotY,
    IReadOnlyList<VectorNode> Children) : VectorNode;

internal sealed record VectorClip(string PathData) : VectorNode;

internal sealed record VectorPath(string PathData, Fill? FillPaint, Fill? StrokePaint, float StrokeWidth, bool EvenOdd) : VectorNode;

internal abstract record Fill;

internal sealed record SolidFill(uint Argb) : Fill;

// Android gradient types: 0 linear, 1 radial, 2 sweep. Coordinates are in the vector's viewport.
internal sealed record GradientFill(
    int Type, float StartX, float StartY, float EndX, float EndY, float CenterX, float CenterY, float Radius,
    uint[] Colors, float[]? Offsets, float Alpha) : Fill;
