using System;
using Avalonia.Platform;
using Avalonia.WebGpu.Interop;
using static Avalonia.WebGpu.Interop.WebGpuNativeMethods;

namespace Avalonia.WebGpu;

/// <summary>
/// Owns a WGPUSurface and keeps it configured for the size and color format being rendered.
/// </summary>
internal sealed unsafe class WebGpuSwapchain : IDisposable
{
    // Limits how often a surface that keeps reporting a suboptimal configuration is reconfigured.
    private const int SuboptimalReconfigureInterval = 60;

    private readonly WebGpuDevice _device;
    private readonly WGPUTextureFormat _format;
    private readonly WGPUTextureUsage _usage;
    private readonly WGPUCompositeAlphaMode _alphaMode;
    private readonly WGPUPresentMode _presentMode;
    private IntPtr _surface;
    private PixelSize _configuredSize;
    private int _framesSinceConfigure;
    private bool _isSuboptimal;

    /// <param name="device">The device to render with.</param>
    /// <param name="surface">The WGPUSurface to present to. The swapchain takes ownership of it.</param>
    /// <param name="colorFormat">The color format of the textures.</param>
    public WebGpuSwapchain(WebGpuDevice device, IntPtr surface, PlatformSurfaceColorFormat colorFormat)
    {
        _device = device;
        _surface = surface;
        ColorFormat = colorFormat;

        var capabilities = GetCapabilities(device, surface);
        try
        {
            _format = SelectFormat(capabilities, colorFormat.Encoding);
            if (_format == WGPUTextureFormat.Undefined)
                throw new WebGpuException($"The WebGPU surface does not support {colorFormat.Encoding} textures");

            // Sampling and copying are only needed for blending that reads back the target.
            _usage = WGPUTextureUsage.RenderAttachment | (capabilities.usages &
                (WGPUTextureUsage.TextureBinding | WGPUTextureUsage.CopySrc | WGPUTextureUsage.CopyDst));

            // The compositor paces frames, so presenting must not block when the implementation allows it.
            _presentMode = SelectFirst(new(capabilities.presentModes, (int)capabilities.presentModeCount),
                [WGPUPresentMode.Mailbox, WGPUPresentMode.Immediate], WGPUPresentMode.Fifo);
            _alphaMode = SelectFirst(new(capabilities.alphaModes, (int)capabilities.alphaModeCount),
                [WGPUCompositeAlphaMode.Premultiplied, WGPUCompositeAlphaMode.Inherit], WGPUCompositeAlphaMode.Auto);
        }
        finally
        {
            wgpuSurfaceCapabilitiesFreeMembers(capabilities);
        }
    }

    public PlatformSurfaceColorFormat ColorFormat { get; }

    public bool IsBgra => _format == WGPUTextureFormat.BGRA8Unorm;

    public static bool SupportsEncoding(WebGpuDevice device, IntPtr surface, PlatformPixelEncoding encoding)
    {
        var capabilities = GetCapabilities(device, surface);
        var format = SelectFormat(capabilities, encoding);
        wgpuSurfaceCapabilitiesFreeMembers(capabilities);
        return format != WGPUTextureFormat.Undefined;
    }

    private static WGPUSurfaceCapabilities GetCapabilities(WebGpuDevice device, IntPtr surface)
    {
        var capabilities = new WGPUSurfaceCapabilities();
        if (wgpuSurfaceGetCapabilities(surface, device.Adapter, &capabilities) != WGPUStatus.Success)
            throw new WebGpuException("Unable to query the capabilities of the WebGPU surface");
        return capabilities;
    }

    private static WGPUTextureFormat SelectFormat(in WGPUSurfaceCapabilities capabilities,
        PlatformPixelEncoding encoding)
    {
        // The surface lists its formats by preference.
        foreach (var format in new ReadOnlySpan<WGPUTextureFormat>(capabilities.formats, (int)capabilities.formatCount))
        {
            var matches = encoding switch
            {
                PlatformPixelEncoding.RgbaF16 => format == WGPUTextureFormat.RGBA16Float,
                PlatformPixelEncoding.Rgba1010102 => format == WGPUTextureFormat.RGB10A2Unorm,
                _ => format is WGPUTextureFormat.BGRA8Unorm or WGPUTextureFormat.RGBA8Unorm
            };
            if (matches)
                return format;
        }

        return WGPUTextureFormat.Undefined;
    }

    private static T SelectFirst<T>(ReadOnlySpan<T> supported, ReadOnlySpan<T> preferred, T fallback)
        where T : unmanaged, Enum
    {
        foreach (var candidate in preferred)
        {
            foreach (var value in supported)
            {
                if (value.Equals(candidate))
                    return candidate;
            }
        }

        return fallback;
    }

    /// <summary>
    /// Gets the texture to render the next frame into. <see cref="Present"/> releases it.
    /// </summary>
    public IntPtr Acquire(PixelSize size)
    {
        if (size != _configuredSize || (_isSuboptimal && _framesSinceConfigure >= SuboptimalReconfigureInterval))
            Configure(size);

        var status = TryAcquire(out var texture);
        if (status is WGPUSurfaceGetCurrentTextureStatus.Outdated or WGPUSurfaceGetCurrentTextureStatus.Lost)
        {
            Configure(size);
            status = TryAcquire(out texture);
        }

        switch (status)
        {
            case WGPUSurfaceGetCurrentTextureStatus.SuccessOptimal:
            case WGPUSurfaceGetCurrentTextureStatus.SuccessSuboptimal:
                _isSuboptimal = status == WGPUSurfaceGetCurrentTextureStatus.SuccessSuboptimal;
                _framesSinceConfigure++;
                return texture;
            case WGPUSurfaceGetCurrentTextureStatus.Timeout:
            case WGPUSurfaceGetCurrentTextureStatus.Outdated:
                throw new RenderTargetNotReadyException();
            default:
                throw new RenderTargetCorruptedException(
                    new WebGpuException($"Unable to get a texture of the WebGPU surface: {status}"));
        }
    }

    private WGPUSurfaceGetCurrentTextureStatus TryAcquire(out IntPtr texture)
    {
        var surfaceTexture = new WGPUSurfaceTexture();
        wgpuSurfaceGetCurrentTexture(_surface, &surfaceTexture);
        texture = surfaceTexture.texture;
        if (surfaceTexture.status is WGPUSurfaceGetCurrentTextureStatus.SuccessOptimal
            or WGPUSurfaceGetCurrentTextureStatus.SuccessSuboptimal)
            return surfaceTexture.status;

        if (texture != IntPtr.Zero)
            wgpuTextureRelease(texture);
        texture = IntPtr.Zero;
        return surfaceTexture.status;
    }

    private void Configure(PixelSize size)
    {
        var configuration = new WGPUSurfaceConfiguration
        {
            device = _device.Device,
            format = _format,
            usage = _usage,
            width = (uint)size.Width,
            height = (uint)size.Height,
            alphaMode = _alphaMode,
            presentMode = _presentMode
        };
        wgpuSurfaceConfigure(_surface, &configuration);
        _configuredSize = size;
        _framesSinceConfigure = 0;
        _isSuboptimal = false;
    }

    /// <summary>
    /// Presents the texture returned by <see cref="Acquire"/> and releases it.
    /// </summary>
    /// <returns>Whether the surface accepted the texture.</returns>
    public bool Present(IntPtr texture)
    {
        var status = wgpuSurfacePresent(_surface);
        wgpuTextureRelease(texture);
        return status == WGPUStatus.Success;
    }

    public void Dispose()
    {
        if (_surface == IntPtr.Zero)
            return;
        if (_configuredSize != default)
            wgpuSurfaceUnconfigure(_surface);
        wgpuSurfaceRelease(_surface);
        _surface = IntPtr.Zero;
    }
}
