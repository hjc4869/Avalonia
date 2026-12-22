using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Avalonia.Browser.Interop;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.Reactive;
using Avalonia.WebGpu;

namespace Avalonia.Browser.Rendering;

internal sealed partial class BrowserWebGpuRenderTarget : BrowserRenderTarget, IWebGpuPlatformSurface
{
    private readonly Func<(PixelSize Size, double Scaling)> _sizeGetter;
    private readonly Func<PlatformSurfaceColorVolume?> _colorVolumeGetter;
    private readonly PlatformSurfaceColorFormat _colorFormat;
    private readonly bool _isBgra;
    private BrowserWebGpuContext? _context;

    public BrowserWebGpuRenderTarget(JSObject js, Func<(PixelSize, double)> sizeGetter,
        Func<PlatformSurfaceColorVolume?> colorVolumeGetter, Action requestRedraw) : base(js)
    {
        AddDeviceReplacedHandler(requestRedraw);
        _sizeGetter = sizeGetter;
        _colorVolumeGetter = colorVolumeGetter;
        _isBgra = js.GetPropertyAsBoolean("isBgra");
        _colorFormat = js.GetPropertyAsBoolean("isHdr")
            ? new(PlatformPixelEncoding.RgbaF16, PlatformColorSpace.ScRgbLinear)
            : default;
    }

    public override bool IsHdr => _colorFormat.IsExtendedRange;

    /// <summary>
    /// False while a lost device is being replaced.
    /// </summary>
    public override bool IsReady => GetDeviceHandle() != 0;

    public override IPlatformGraphicsContext PlatformGraphicsContext
    {
        get
        {
            if (_context is null or { IsLost: true })
                _context = new BrowserWebGpuContext(GetDeviceHandle());
            return _context;
        }
    }

    /// <summary>
    /// Requests the device of the calling thread, which has to happen before it creates render targets.
    /// </summary>
    /// <returns>Whether WebGPU is available.</returns>
    [JSImport("WebGpuRenderTarget.initialize", AvaloniaModule.MainModuleName)]
    public static partial Task<bool> InitializeAsync();

    [JSImport("WebGpuRenderTarget.getDeviceHandle", AvaloniaModule.MainModuleName)]
    internal static partial int GetDeviceHandle();

    [JSImport("WebGpuRenderTarget.addDeviceReplacedHandler", AvaloniaModule.MainModuleName)]
    private static partial void AddDeviceReplacedHandler([JSMarshalAs<JSType.Function>] Action handler);

    [JSImport("WebGpuRenderTarget.beginFrame", AvaloniaModule.MainModuleName)]
    private static partial int BeginFrame(JSObject target, int width, int height);

    // emdawnwebgpu is part of the Skia archive.
    [LibraryImport("libSkiaSharp")]
    private static partial void wgpuTextureRelease(IntPtr texture);

    public IWebGpuPlatformSurfaceRenderTarget CreateWebGpuRenderTarget(IWebGpuPlatformGraphicsContext context) =>
        new SurfaceRenderTarget(this);

    private sealed class SurfaceRenderTarget(BrowserWebGpuRenderTarget target) : IWebGpuPlatformSurfaceRenderTarget
    {
        public PlatformSurfaceColorFormat ColorFormat => target._colorFormat;

        public IWebGpuPlatformSurfaceRenderingSession BeginDraw(IRenderTarget.RenderTargetSceneInfo sceneInfo)
        {
            var (size, scaling) = target._sizeGetter();
            var texture = BeginFrame(target.Js, size.Width, size.Height);
            if (texture == 0)
                throw new RenderTargetNotReadyException();
            return new Session(target, texture, size, scaling);
        }

        public void Dispose()
        {
            // The canvas owns the textures.
        }
    }

    private sealed class Session(BrowserWebGpuRenderTarget target, IntPtr texture, PixelSize size, double scaling)
        : IWebGpuPlatformSurfaceRenderingSession
    {
        private bool _disposed;

        public IntPtr Texture => texture;
        public PixelSize Size => size;
        public double Scaling => scaling;
        public bool IsBgra => target._isBgra;
        public PlatformSurfaceColorFormat ColorFormat => target._colorFormat;
        public PlatformSurfaceColorVolume? PreferredColorVolume { get; } =
            target.IsHdr ? target._colorVolumeGetter() : null;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            wgpuTextureRelease(texture);
        }
    }
}

/// <summary>
/// The device that the browser created for the calling thread.
/// </summary>
internal sealed partial class BrowserWebGpuContext : IWebGpuPlatformGraphicsContext
{
    private static IntPtr s_instance;

    [LibraryImport("libSkiaSharp")]
    private static partial IntPtr wgpuCreateInstance(IntPtr descriptor);

    [LibraryImport("libSkiaSharp")]
    private static partial IntPtr wgpuDeviceGetQueue(IntPtr device);

    public BrowserWebGpuContext(IntPtr device)
    {
        if (s_instance == IntPtr.Zero)
            s_instance = wgpuCreateInstance(IntPtr.Zero);
        Device = device;
        Queue = wgpuDeviceGetQueue(device);
    }

    public IntPtr Instance => s_instance;
    public IntPtr Device { get; }
    public IntPtr Queue { get; }
    public bool CanWaitForGpu => false;

    // The device is created without it, see webGpuRenderTarget.ts.
    public bool SupportsDualSourceBlending => false;

    public bool IsLost => BrowserWebGpuRenderTarget.GetDeviceHandle() != Device;

    public IDisposable EnsureCurrent() => Disposable.Empty;

    public object? TryGetFeature(Type featureType) => null;

    public IWebGpuPlatformSurfaceRenderTarget? TryCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) =>
        TryGetSurface(surfaces)?.CreateWebGpuRenderTarget(this);

    public bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) =>
        TryGetSurface(surfaces)?.IsReady == true;

    private static IWebGpuPlatformSurface? TryGetSurface(IEnumerable<IPlatformRenderSurface> surfaces)
    {
        foreach (var surface in surfaces)
        {
            if (surface is IWebGpuPlatformSurface webGpuSurface)
                return webGpuSurface;
        }

        return null;
    }

    public void Dispose()
    {
        // The device belongs to the page and outlives the renderer.
    }
}
