using System;
using System.Collections.Generic;
using Avalonia.Logging;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.WebGpu;

namespace Avalonia.X11.WebGpu;

internal static class X11WebGpuSupport
{
    public static WebGpuPlatformGraphics? TryInitialize(X11Info info, WebGpuOptions? options)
    {
        return WebGpuPlatformGraphics.TryCreate(options,
            new Dictionary<Type, object>
            {
                [typeof(IWebGpuPlatformSurfaceFactory)] = new SurfaceFactory(info.DeferredDisplay)
            }, CanPresent);
    }

    /// <summary>
    /// Presents a few frames to a hidden window. Drivers can fail to present to an X server although they
    /// report support for it, for example Mesa without DRI3.
    /// </summary>
    private static bool CanPresent(WebGpuDevice device)
    {
        // Mesa breaks the connection when it fails, and Xlib exits the process on the next use of a broken
        // connection. The check uses one of its own, which is only closed when everything went well.
        var display = XLib.XOpenDisplay(IntPtr.Zero);
        if (display == IntPtr.Zero)
        {
            device.Dispose();
            return false;
        }

        var size = new PixelSize(16, 16);
        var window = XLib.XCreateSimpleWindow(display, XLib.XDefaultRootWindow(display), 0, 0, size.Width,
            size.Height, 0, IntPtr.Zero, IntPtr.Zero);
        XLib.XSync(display, false);

        // Dawn destroys the swapchain some time after its release, which still needs the connection. Destroying
        // the device doesn't leave anything behind.
        using (device)
        using (var swapchain = new WebGpuSwapchain(device, WebGpuInstance.CreateXlibSurface(display, window), default))
        {
            for (var i = 0; i < 3; i++)
            {
                try
                {
                    swapchain.Present(swapchain.Acquire(size));
                }
                catch (Exception e) when (e is RenderTargetNotReadyException or RenderTargetCorruptedException)
                {
                    Logger.TryGet(LogEventLevel.Warning, WebGpuPlatformGraphics.LogArea)?.Log(null,
                        "Unable to present to a test window: {0}", e);
                    return false;
                }

                if (device.IsLost)
                    return false;
            }
        }

        XLib.XCloseDisplay(display);
        return true;
    }

    private sealed class SurfaceFactory(IntPtr display) : IWebGpuPlatformSurfaceFactory
    {
        public IWebGpuPlatformSurface? TryCreateSurface(IPlatformRenderSurface surface) =>
            surface is INativePlatformHandleSurface { HandleDescriptor: "XID" } handle
                ? new Surface(display, handle)
                : null;
    }

    private sealed class Surface(IntPtr display, INativePlatformHandleSurface handle) : IWebGpuPlatformSurface
    {
        public bool IsReady => handle.IsReady;

        public IWebGpuPlatformSurfaceRenderTarget CreateWebGpuRenderTarget(IWebGpuPlatformGraphicsContext context) =>
            new RenderTarget((WebGpuDevice)context, display, handle);
    }

    private sealed class RenderTarget(WebGpuDevice device, IntPtr display, INativePlatformHandleSurface handle)
        : WebGpuSurfaceRenderTarget(device, WebGpuInstance.CreateXlibSurface(display, handle.Handle), default)
    {
        public override PlatformRenderTargetState State =>
            IsDisposed ? PlatformRenderTargetState.Disposed : PlatformRenderTargetState.Ready;

        protected override (PixelSize, double) GetFrameSize(in IRenderTarget.RenderTargetSceneInfo sceneInfo) =>
            (handle.Size, handle.Scaling);
    }
}
