using System;
using Avalonia.Metadata;
using Avalonia.Platform;
using SkiaSharp;

namespace Avalonia.Skia
{
    /// <summary>
    /// Custom render session for Skia render target.
    /// </summary>
    public interface ISkiaGpuRenderSession : IDisposable
    {
        /// <summary>
        /// GrContext used by this session, or null when the session draws with Skia Graphite.
        /// </summary>
        GRContext? GrContext { get; }

        /// <summary>
        /// Canvas that will be used to render.
        /// </summary>
        SKSurface SkSurface { get; }

        /// <summary>
        /// Scaling factor.
        /// </summary>
        double ScaleFactor { get; }
        
        GRSurfaceOrigin SurfaceOrigin { get; }

        /// <summary>
        /// The pixel encoding and color space <see cref="SkSurface"/> was created with.
        /// </summary>
        PlatformSurfaceColorFormat ColorFormat => default;

        /// <summary>
        /// The color volume the platform preferred for the target surface when the session began,
        /// or null when the platform can't report one.
        /// </summary>
        PlatformSurfaceColorVolume? PreferredColorVolume => null;
    }

    [PrivateApi]
    public interface ISkiaGpuRenderSessionWithPartialPresentation : ISkiaGpuRenderSession
    {
        IPartialPresentationFeature? PartialPresentation { get; }
    }
}
