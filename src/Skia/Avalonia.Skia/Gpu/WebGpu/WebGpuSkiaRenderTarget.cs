using System;
using Avalonia.Platform;
using Avalonia.WebGpu;
using SkiaSharp;

namespace Avalonia.Skia.WebGpu;

internal sealed class WebGpuSkiaRenderTarget : ISkiaGpuRenderTarget
{
    private readonly WebGpuSkiaGpu _gpu;
    private readonly IWebGpuPlatformSurfaceRenderTarget _target;

    public WebGpuSkiaRenderTarget(WebGpuSkiaGpu gpu, IWebGpuPlatformSurfaceRenderTarget target)
    {
        _gpu = gpu;
        _target = target;
    }

    // A render target belongs to the device it was created with, so losing that requires a new one.
    public PlatformRenderTargetState State => _gpu.IsLost ? PlatformRenderTargetState.Corrupted : _target.State;

    public PlatformSurfaceColorFormat ColorFormat => _target.ColorFormat;

    public void Dispose()
    {
        using (_gpu.EnsureCurrent())
            _target.Dispose();
    }

    public ISkiaGpuRenderSession BeginRenderingSession(IRenderTarget.RenderTargetSceneInfo sceneInfo)
    {
        var restoreContext = _gpu.EnsureCurrent();
        IWebGpuPlatformSurfaceRenderingSession? session = null;
        try
        {
            session = _target.BeginDraw(sceneInfo);

            using var texture = SKGraphiteBackendTexture.CreateDawn(session.Texture);
            var surface = SKSurface.Create(_gpu.GraphiteRecorder, texture,
                session.ColorFormat.ToSkColorType(session.IsBgra ? SKColorType.Bgra8888 : SKColorType.Rgba8888),
                session.ColorFormat.ToSkColorSpace(session.PreferredColorVolume),
                _gpu.SurfaceProperties);
            if (surface is null)
                throw new InvalidOperationException("Unable to create a Skia surface from the WebGPU texture");

            return new Session(_gpu, session, surface, restoreContext);
        }
        catch
        {
            session?.Dispose();
            restoreContext.Dispose();
            throw;
        }
    }

    private sealed class Session(
        WebGpuSkiaGpu gpu,
        IWebGpuPlatformSurfaceRenderingSession session,
        SKSurface surface,
        IDisposable restoreContext) : ISkiaGpuRenderSession
    {
        private bool _disposed;

        public GRContext? GrContext => null;
        public SKSurface SkSurface => surface;
        public double ScaleFactor => session.Scaling;
        public GRSurfaceOrigin SurfaceOrigin => GRSurfaceOrigin.TopLeft;
        public PlatformSurfaceColorFormat ColorFormat => session.ColorFormat;
        public PlatformSurfaceColorVolume? PreferredColorVolume => session.PreferredColorVolume;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try
            {
                gpu.Flush();
                surface.Dispose();
            }
            finally
            {
                try
                {
                    session.Dispose();
                    gpu.EndFrame();
                }
                finally
                {
                    restoreContext.Dispose();
                }
            }
        }
    }
}
