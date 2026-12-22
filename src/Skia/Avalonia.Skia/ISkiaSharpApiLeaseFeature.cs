using System;
using Avalonia.Metadata;
using Avalonia.Platform;
using SkiaSharp;

namespace Avalonia.Skia;

[Unstable]
public interface ISkiaSharpApiLeaseFeature
{
    public ISkiaSharpApiLease Lease();
}

[Unstable]
public interface ISkiaSharpApiLease : IDisposable
{
    SKCanvas SkCanvas { get; }
    GRContext? GrContext { get; }

    /// <summary>
    /// The recorder to create Skia Graphite surfaces and textures with, or null when the surface isn't
    /// drawn by Graphite. Graphite has no <see cref="GrContext"/>. The recorder must not be snapped.
    /// </summary>
    SKGraphiteRecorder? GraphiteRecorder => null;

    SKSurface? SkSurface { get; }
    double CurrentOpacity { get; }

    /// <summary>
    /// Copies an area of a surface into a raster image, converting it to the given format. Unlike
    /// <see cref="SKSurface.ReadPixels(SKImageInfo, IntPtr, int, int, int)"/>, this also works for surfaces
    /// created with <see cref="GraphiteRecorder"/>.
    /// </summary>
    /// <param name="surface">The surface to read, for example <see cref="SkSurface"/>.</param>
    /// <param name="info">The format of the image. Its size has to match <paramref name="source"/>.</param>
    /// <param name="source">The area to copy, in pixels of the surface.</param>
    /// <param name="completed">
    /// Receives the image, which it has to dispose, or null if the area can't be read. It runs before the method
    /// returns, except with WebGPU in a browser, where it runs after the lease ended.
    /// </param>
    void RequestReadPixels(SKSurface surface, SKImageInfo info, SKRectI source, Action<SKImage?> completed) =>
        completed(SkiaPixelReader.TryRead(surface, info, source));

    ISkiaSharpPlatformGraphicsApiLease? TryLeasePlatformGraphicsApi();

    /// <summary>
    /// The pixel encoding and color space of the surface being drawn into. Use this to decide whether
    /// wide gamut or extended range colors can be emitted, and to tone map when they can't.
    /// </summary>
    PlatformSurfaceColorFormat ColorFormat => default;

    /// <summary>
    /// The Skia color space of the surface being drawn into, or null when the surface isn't color managed.
    /// </summary>
    SKColorSpace? SkColorSpace => null;

    /// <summary>
    /// The color volume the platform prefers for the surface being drawn into, or null when the
    /// platform can't report one. Snapshotted when the frame started, so it stays stable for the
    /// whole lease.
    /// </summary>
    PlatformSurfaceColorVolume? PreferredColorVolume => null;
}

[Unstable]
public interface ISkiaSharpPlatformGraphicsApiLease : IDisposable
{
    IPlatformGraphicsContext Context { get; }
}
