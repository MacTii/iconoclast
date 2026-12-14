using SkiaSharp;

namespace Iconoclast.Infrastructure.Android.Icons;

// Draws a resolved IconDrawable into a PNG. A plain raster icon is returned untouched; anything
// composed (adaptive layers, vectors, insets) is rendered here.
internal static class IconRenderer
{
    public const int Size = 96;

    // Adaptive layers are 108dp squares of which launchers show only the centre 72dp.
    private const float AdaptiveLayer = 108f;
    private const float AdaptiveViewport = 72f;

    // Rounded-square mask, close to what most launchers apply to adaptive icons.
    private const float MaskCornerRatio = 0.22f;

    public static byte[]? Render(IconDrawable drawable)
    {
        if (drawable is RasterDrawable raster)
            return raster.Bytes;

        using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null)
            return null;

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var full = new SKRect(0, 0, Size, Size);

        if (drawable is AdaptiveDrawable adaptive)
        {
            using var mask = new SKPath();
            mask.AddRoundRect(full, Size * MaskCornerRatio, Size * MaskCornerRatio);
            canvas.ClipPath(mask, antialias: true);

            // Scale the 108dp layer so its centre 72dp exactly covers the canvas.
            var overflow = (AdaptiveLayer - AdaptiveViewport) / 2f * (Size / AdaptiveViewport);
            var layer = new SKRect(-overflow, -overflow, Size + overflow, Size + overflow);
            Draw(canvas, adaptive.Background, layer);
            Draw(canvas, adaptive.Foreground, layer);
        }
        else
        {
            Draw(canvas, drawable, full);
        }

        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png?.ToArray();
    }

    private static void Draw(SKCanvas canvas, IconDrawable? drawable, SKRect bounds)
    {
        switch (drawable)
        {
            case ColorDrawable color:
                using (var paint = new SKPaint { Color = new SKColor(color.Argb), IsAntialias = true })
                    canvas.DrawRect(bounds, paint);
                break;

            case RasterDrawable raster:
                using (var bitmap = SKBitmap.Decode(raster.Bytes))
                using (var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true })
                    if (bitmap is not null)
                        canvas.DrawBitmap(bitmap, bounds, paint);
                break;

            case InsetDrawable inset:
                Draw(canvas, inset.Inner, new SKRect(
                    bounds.Left + bounds.Width * inset.Left,
                    bounds.Top + bounds.Height * inset.Top,
                    bounds.Right - bounds.Width * inset.Right,
                    bounds.Bottom - bounds.Height * inset.Bottom));
                break;

            case LayerListDrawable list:
                foreach (var layer in list.Layers)
                    Draw(canvas, layer, bounds);
                break;

            case AdaptiveDrawable nested:
                Draw(canvas, nested.Background, bounds);
                Draw(canvas, nested.Foreground, bounds);
                break;

            case VectorDrawable vector:
                canvas.Save();
                canvas.Translate(bounds.Left, bounds.Top);
                canvas.Scale(bounds.Width / vector.ViewportWidth, bounds.Height / vector.ViewportHeight);
                DrawVectorNodes(canvas, vector.Children, vector.Alpha);
                canvas.Restore();
                break;
        }
    }

    private static void DrawVectorNodes(SKCanvas canvas, IReadOnlyList<VectorNode> nodes, float alpha)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case VectorGroup group:
                    canvas.Save();
                    // Android applies: translate(-pivot) → scale → rotate → translate(pivot + translate).
                    canvas.Translate(group.TranslateX + group.PivotX, group.TranslateY + group.PivotY);
                    canvas.RotateDegrees(group.Rotation);
                    canvas.Scale(group.ScaleX, group.ScaleY);
                    canvas.Translate(-group.PivotX, -group.PivotY);
                    DrawVectorNodes(canvas, group.Children, alpha);
                    canvas.Restore();
                    break;

                case VectorClip clip:
                    // A clip-path limits the rest of its group; the group's Save/Restore scopes it.
                    using (var path = SKPath.ParseSvgPathData(clip.PathData))
                        if (path is not null)
                            canvas.ClipPath(path, antialias: true);
                    break;

                case VectorPath vectorPath:
                    using (var path = SKPath.ParseSvgPathData(vectorPath.PathData))
                    {
                        if (path is null)
                            break;
                        path.FillType = vectorPath.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
                        DrawPaint(canvas, path, vectorPath.FillPaint, alpha, SKPaintStyle.Fill, 0);
                        if (vectorPath.StrokeWidth > 0)
                            DrawPaint(canvas, path, vectorPath.StrokePaint, alpha, SKPaintStyle.Stroke, vectorPath.StrokeWidth);
                    }
                    break;
            }
        }
    }

    private static void DrawPaint(SKCanvas canvas, SKPath path, Fill? fill, float alpha, SKPaintStyle style, float strokeWidth)
    {
        if (fill is null)
            return;

        using var paint = new SKPaint { IsAntialias = true, Style = style, StrokeWidth = strokeWidth };
        switch (fill)
        {
            case SolidFill solid:
                var color = new SKColor(solid.Argb);
                paint.Color = color.WithAlpha((byte)(color.Alpha * alpha));
                break;

            case GradientFill gradient:
                var colors = gradient.Colors.Select(c => new SKColor(c)).ToArray();
                paint.Shader = gradient.Type switch
                {
                    1 => SKShader.CreateRadialGradient(new SKPoint(gradient.CenterX, gradient.CenterY),
                        Math.Max(gradient.Radius, 0.01f), colors, gradient.Offsets, SKShaderTileMode.Clamp),
                    2 => SKShader.CreateSweepGradient(new SKPoint(gradient.CenterX, gradient.CenterY), colors, gradient.Offsets),
                    _ => SKShader.CreateLinearGradient(new SKPoint(gradient.StartX, gradient.StartY),
                        new SKPoint(gradient.EndX, gradient.EndY), colors, gradient.Offsets, SKShaderTileMode.Clamp)
                };
                // The paint's alpha modulates the shader output.
                paint.Color = SKColors.Black.WithAlpha((byte)(255 * gradient.Alpha * alpha));
                break;
        }

        canvas.DrawPath(path, paint);
    }
}
