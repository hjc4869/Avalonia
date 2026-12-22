using System;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.Wayland.Server.Interop;
using Avalonia.Wayland.Server.Persistent;
using Avalonia.WebGpu;
using Avalonia.WebGpu.Interop;
using NWayland.Protocols.Wayland;

namespace Avalonia.Wayland.Server.Transient.Rendering;

/// <summary>
/// Renders with Dawn, whose Vulkan driver allocates the buffers of the <c>wl_surface</c> and commits
/// them when a frame is presented.
/// </summary>
internal sealed class WaylandWebGpuPlatformGraphics : WaylandPlatformGraphics.IWaylandGraphics
{
    private readonly WebGpuPlatformGraphics _graphics;
    private readonly IntPtr _display;

    private WaylandWebGpuPlatformGraphics(WebGpuPlatformGraphics graphics, IntPtr display,
        PlatformSurfaceColorFormat colorFormat)
    {
        _graphics = graphics;
        _display = display;
        ColorFormat = colorFormat;
    }

    public PlatformSurfaceColorFormat ColorFormat { get; }

    /// <param name="connection">The connection surfaces belong to.</param>
    /// <param name="compositor">Creates the surface that color format support is checked with.</param>
    /// <param name="colorSpace">
    /// The color space the compositor interprets surfaces in. <see cref="PlatformColorSpace.Unmanaged"/>
    /// selects standard 8-bit output.
    /// </param>
    public static WaylandWebGpuPlatformGraphics? TryCreate(WaylandConnection connection, WlCompositor compositor,
        PlatformColorSpace colorSpace)
    {
        var graphics = WebGpuPlatformGraphics.TryCreate(AvaloniaLocator.Current.GetService<WebGpuOptions>());
        if (graphics is null)
            return null;

        var display = connection.Display.Handle;
        if (TrySelectColorFormat(graphics, display, compositor, colorSpace) is { } colorFormat)
            return new WaylandWebGpuPlatformGraphics(graphics, display, colorFormat);

        graphics.Dispose();
        return null;
    }

    private static PlatformSurfaceColorFormat? TrySelectColorFormat(WebGpuPlatformGraphics graphics, IntPtr display,
        WlCompositor compositor, PlatformColorSpace colorSpace)
    {
        // 10-bit formats carry only two alpha bits, so they are limited to PQ, which FP16 may not be available for.
        ReadOnlySpan<PlatformPixelEncoding> encodings = colorSpace switch
        {
            PlatformColorSpace.Unmanaged => [PlatformPixelEncoding.Default],
            PlatformColorSpace.Rec2020Pq => [PlatformPixelEncoding.RgbaF16, PlatformPixelEncoding.Rgba1010102],
            _ => [PlatformPixelEncoding.RgbaF16]
        };

        using var wlSurface = compositor.CreateSurface(null);
        var surface = WebGpuInstance.CreateWaylandSurface(display, wlSurface.Handle);
        try
        {
            foreach (var encoding in encodings)
            {
                if (graphics.SupportsColorFormat(surface, encoding))
                    return new PlatformSurfaceColorFormat(encoding, colorSpace);
            }

            return null;
        }
        finally
        {
            WebGpuNativeMethods.wgpuSurfaceRelease(surface);
            wlSurface.Destroy();
        }
    }

    public IPlatformGraphicsContext CreateContext() => _graphics.CreateContext();

    public IPlatformRenderSurface CreateRenderSurface(WSurface surface) => new Surface(surface, this);

    public void Dispose() => _graphics.Dispose();

    private sealed class Surface(WSurface surface, WaylandWebGpuPlatformGraphics graphics) : IWebGpuPlatformSurface
    {
        public bool IsReady => surface.State.IsReady;

        public IWebGpuPlatformSurfaceRenderTarget CreateWebGpuRenderTarget(IWebGpuPlatformGraphicsContext context) =>
            new RenderTarget(surface, (WebGpuDevice)context, graphics);
    }

    private sealed class RenderTarget : WebGpuSurfaceRenderTarget
    {
        private readonly WSurface _surface;

        public RenderTarget(WSurface surface, WebGpuDevice device, WaylandWebGpuPlatformGraphics graphics)
            : base(device, WebGpuInstance.CreateWaylandSurface(graphics._display, surface.WlSurface!.Handle),
                graphics.ColorFormat)
        {
            _surface = surface;
            _surface.RegisterRenderTarget(this);
        }

        public override PlatformRenderTargetState State =>
            IsDisposed ? PlatformRenderTargetState.Disposed : _surface.State;

        protected override PlatformSurfaceColorVolume? PreferredColorVolume => _surface.PreferredColorVolume;

        protected override (PixelSize, double) GetFrameSize(in IRenderTarget.RenderTargetSceneInfo sceneInfo) =>
            (sceneInfo.Size, sceneInfo.Scaling);

        protected override void OnPresenting(in IRenderTarget.RenderTargetSceneInfo sceneInfo,
            PlatformSurfaceColorVolume? colorVolume)
        {
            // Presenting commits the surface, so its per-frame state has to be staged right before.
            _surface.ApplyHdrOutput(colorVolume);
            _surface.OnBeforeNewBufferAttached(sceneInfo);
        }

        protected override void OnPresentFailed() => _surface.OnBufferAttachAborted();

        public override void Dispose()
        {
            if (!IsDisposed)
                _surface.UnregisterRenderTarget(this);
            base.Dispose();
        }
    }
}
