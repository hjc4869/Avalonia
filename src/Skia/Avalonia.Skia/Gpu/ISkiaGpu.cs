using System;
using System.Collections.Generic;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using SkiaSharp;

namespace Avalonia.Skia
{
    /// <summary>
    /// Custom Skia gpu instance.
    /// </summary>
    internal interface ISkiaGpu : IPlatformGraphicsContext
    {
        /// <summary>
        /// Gets the platform graphics context.
        /// </summary>
        IPlatformGraphicsContext? PlatformGraphicsContext { get; }

        /// <summary>
        /// Attempts to create custom render target from given surfaces.
        /// </summary>
        /// <param name="surfaces">Surfaces.</param>
        /// <returns>Created render target or <see langword="null"/> if it fails.</returns>
        ISkiaGpuRenderTarget? TryCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces);

        /// <summary>
        /// Checks if a render target can be created for the given surfaces and the preferred surface is ready.
        /// </summary>
        bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces);

        /// <summary>
        /// Creates an offscreen render target surface
        /// </summary>
        /// <param name="size">size in pixels.</param>
        /// <param name="session">An optional custom render session.</param>
        ISkiaSurface? TryCreateSurface(PixelSize size, ISkiaGpuRenderSession? session);

        /// <summary>
        /// Tries to get a <see cref="GRContext"/>.
        /// </summary>
        /// <returns>A <see cref="GRContext"/>.</returns>
        IScopedResource<GRContext>? TryGetGrContext();

        /// <summary>
        /// Gets the recorder that Skia Graphite surfaces and textures belong to, or null for GPU backends
        /// drawing through a <see cref="GRContext"/>.
        /// </summary>
        SKGraphiteRecorder? GraphiteRecorder => null;

        /// <summary>
        /// Creates an offscreen surface with the given format, or returns null to create it from the
        /// <see cref="GRContext"/>.
        /// </summary>
        SKSurface? TryCreateOffscreenSurface(SKImageInfo info) => null;

        /// <summary>
        /// Submits pending Graphite recordings, so that commands issued by others run after them.
        /// </summary>
        void Flush()
        {
        }

        /// <summary>
        /// Copies an area of a Graphite surface into a raster image of the same size, passing null when that
        /// fails. The callback runs before the method returns if the platform can wait for the GPU, otherwise
        /// some time later.
        /// </summary>
        void RequestReadPixels(SKSurface surface, SKImageInfo info, SKRectI source, Action<SKImage?> completed) =>
            throw new NotSupportedException();
    }
    
    public interface ISkiaSurface : IDisposable
    {
        SKSurface Surface { get; }
        bool CanBlit { get; }
        void Blit(SKCanvas canvas);
    }
}
