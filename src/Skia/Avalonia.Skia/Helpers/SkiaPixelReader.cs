using SkiaSharp;

namespace Avalonia.Skia;

internal static class SkiaPixelReader
{
    /// <summary>
    /// Copies an area of a raster or Ganesh surface into a raster image, or returns null if it can't be read.
    /// </summary>
    public static SKImage? TryRead(SKSurface surface, SKImageInfo info, SKRectI source)
    {
        using var bitmap = new SKBitmap();
        if (!bitmap.TryAllocPixels(info)
            || !surface.ReadPixels(info, bitmap.GetPixels(), bitmap.RowBytes, source.Left, source.Top))
            return null;

        // An immutable bitmap shares its pixels with the image instead of copying them.
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }
}
