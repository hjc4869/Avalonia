using System;
using Avalonia.Platform;

namespace Avalonia.WebGpu;

/// <summary>
/// Renders to a WGPUSurface created from a native window.
/// </summary>
internal abstract class WebGpuSurfaceRenderTarget : IWebGpuPlatformSurfaceRenderTarget
{
    private readonly WebGpuSwapchain _swapchain;

    protected WebGpuSurfaceRenderTarget(WebGpuDevice device, IntPtr surface, PlatformSurfaceColorFormat colorFormat)
    {
        try
        {
            _swapchain = new WebGpuSwapchain(device, surface, colorFormat);
        }
        catch
        {
            Interop.WebGpuNativeMethods.wgpuSurfaceRelease(surface);
            throw;
        }
    }

    public PlatformSurfaceColorFormat ColorFormat => _swapchain.ColorFormat;

    public abstract PlatformRenderTargetState State { get; }

    protected bool IsDisposed { get; private set; }

    /// <summary>
    /// Read once per frame, so that a frame sees one consistent value.
    /// </summary>
    protected virtual PlatformSurfaceColorVolume? PreferredColorVolume => null;

    protected abstract (PixelSize Size, double Scaling) GetFrameSize(in IRenderTarget.RenderTargetSceneInfo sceneInfo);

    /// <summary>
    /// Called immediately before the frame is presented.
    /// </summary>
    protected virtual void OnPresenting(in IRenderTarget.RenderTargetSceneInfo sceneInfo,
        PlatformSurfaceColorVolume? colorVolume)
    {
    }

    protected virtual void OnPresentFailed()
    {
    }

    public IWebGpuPlatformSurfaceRenderingSession BeginDraw(IRenderTarget.RenderTargetSceneInfo sceneInfo)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!State.IsReady)
            throw new RenderTargetNotReadyException();

        var (size, scaling) = GetFrameSize(sceneInfo);
        size = new PixelSize(Math.Max(1, size.Width), Math.Max(1, size.Height));
        return new Session(this, _swapchain.Acquire(size), size, scaling, sceneInfo, PreferredColorVolume);
    }

    public virtual void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        _swapchain.Dispose();
    }

    private sealed class Session(
        WebGpuSurfaceRenderTarget target,
        IntPtr texture,
        PixelSize size,
        double scaling,
        IRenderTarget.RenderTargetSceneInfo sceneInfo,
        PlatformSurfaceColorVolume? preferredColorVolume) : IWebGpuPlatformSurfaceRenderingSession
    {
        private bool _disposed;

        public IntPtr Texture => texture;
        public PixelSize Size => size;
        public double Scaling => scaling;
        public bool IsBgra => target._swapchain.IsBgra;
        public PlatformSurfaceColorFormat ColorFormat => target.ColorFormat;
        public PlatformSurfaceColorVolume? PreferredColorVolume => preferredColorVolume;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            target.OnPresenting(sceneInfo, preferredColorVolume);
            if (!target._swapchain.Present(texture))
                target.OnPresentFailed();
        }
    }
}
