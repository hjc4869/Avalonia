using System;
using System.Collections.Generic;
using Avalonia.Metadata;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;

namespace Avalonia.WebGpu;

/// <summary>
/// A WebGPU device used for rendering. Handles are the C API objects of the WebGPU implementation
/// Skia is linked to: Dawn on native platforms, emdawnwebgpu in the browser. The context owns them.
/// </summary>
[Unstable, NotClientImplementable]
public interface IWebGpuPlatformGraphicsContext : IPlatformGraphicsContext
{
    /// <summary>The <c>WGPUInstance</c> handle.</summary>
    IntPtr Instance { get; }

    /// <summary>The <c>WGPUDevice</c> handle.</summary>
    IntPtr Device { get; }

    /// <summary>The <c>WGPUQueue</c> handle.</summary>
    IntPtr Queue { get; }

    /// <summary>
    /// Whether the calling thread can block until the GPU finishes its work. Browsers complete GPU work
    /// from their event loop, so a blocking wait never returns there.
    /// </summary>
    [PrivateApi]
    bool CanWaitForGpu { get; }

    /// <summary>
    /// Whether the device blends with two fragment outputs, which subpixel text antialiasing relies on.
    /// </summary>
    [PrivateApi]
    bool SupportsDualSourceBlending { get; }

    /// <summary>
    /// Creates a render target for the first supported surface, or returns null when none is supported.
    /// </summary>
    [PrivateApi]
    IWebGpuPlatformSurfaceRenderTarget? TryCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces);

    /// <summary>
    /// Whether the surface <see cref="TryCreateRenderTarget"/> would pick can be rendered to now.
    /// </summary>
    [PrivateApi]
    bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces);
}

/// <summary>
/// A surface that can present WebGPU textures.
/// </summary>
[PrivateApi]
public interface IWebGpuPlatformSurface : IPlatformRenderSurface
{
    IWebGpuPlatformSurfaceRenderTarget CreateWebGpuRenderTarget(IWebGpuPlatformGraphicsContext context);
}

[PrivateApi]
public interface IWebGpuPlatformSurfaceRenderTarget : IDisposable, IPlatformRenderSurfaceRenderTarget
{
    IWebGpuPlatformSurfaceRenderingSession BeginDraw(IRenderTarget.RenderTargetSceneInfo sceneInfo);

    /// <summary>The negotiated color format of the textures sessions render into.</summary>
    PlatformSurfaceColorFormat ColorFormat => default;
}

/// <summary>
/// A frame in progress. Disposing the session presents its texture.
/// </summary>
[PrivateApi]
public interface IWebGpuPlatformSurfaceRenderingSession : IDisposable
{
    /// <summary>The <c>WGPUTexture</c> to render into, valid until the session is disposed.</summary>
    IntPtr Texture { get; }

    PixelSize Size { get; }

    double Scaling { get; }

    /// <summary>Whether an 8-bit <see cref="Texture"/> stores its channels in BGRA order.</summary>
    bool IsBgra { get; }

    /// <summary>The pixel encoding and color space of <see cref="Texture"/>.</summary>
    PlatformSurfaceColorFormat ColorFormat => default;

    /// <summary>The color volume the platform preferred when the session began.</summary>
    PlatformSurfaceColorVolume? PreferredColorVolume => null;
}

/// <summary>
/// Implemented by rendering backends that can draw with a WebGPU device.
/// </summary>
[PrivateApi]
public interface IWebGpuRenderInterface
{
    /// <summary>
    /// Whether the rendering backend was built with WebGPU support.
    /// </summary>
    bool IsWebGpuSupported { get; }
}
