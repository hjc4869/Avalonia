using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Logging;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;

namespace Avalonia.WebGpu;

/// <summary>
/// Turns the native surfaces of a windowing backend into WebGPU surfaces.
/// </summary>
internal interface IWebGpuPlatformSurfaceFactory
{
    IWebGpuPlatformSurface? TryCreateSurface(IPlatformRenderSurface surface);
}

/// <summary>
/// WebGPU rendering through the native Dawn library.
/// </summary>
internal sealed class WebGpuPlatformGraphics : IPlatformGraphics, IDisposable
{
    public const string LogArea = "WebGPU";

    private readonly WebGpuOptions _options;
    private readonly IReadOnlyDictionary<Type, object>? _features;
    private readonly List<WeakReference<WebGpuDevice>> _devices = new();
    private WebGpuDevice? _firstDevice;

    private WebGpuPlatformGraphics(WebGpuOptions options, IReadOnlyDictionary<Type, object>? features)
    {
        _options = options;
        _features = features;
        _firstDevice = CreateDevice();
    }

    public bool UsesSharedContext => false;

    public IPlatformGraphicsContext CreateContext() =>
        Interlocked.Exchange(ref _firstDevice, null) ?? CreateDevice();

    public IPlatformGraphicsContext GetSharedContext() => throw new NotSupportedException();

    /// <summary>
    /// Creates the platform graphics, or logs the reason and returns null when WebGPU is unavailable.
    /// </summary>
    /// <param name="options">The options to create devices with.</param>
    /// <param name="features">Features exposed by the created contexts.</param>
    /// <param name="canPresent">
    /// Checks whether a device can present to the window system, and disposes the device. Dawn picks adapters
    /// without considering it.
    /// </param>
    public static WebGpuPlatformGraphics? TryCreate(WebGpuOptions? options,
        IReadOnlyDictionary<Type, object>? features = null, Func<WebGpuDevice, bool>? canPresent = null)
    {
        if (AvaloniaLocator.Current.GetService<IPlatformRenderInterface>()
            is not IWebGpuRenderInterface { IsWebGpuSupported: true })
        {
            Logger.TryGet(LogEventLevel.Warning, LogArea)?.Log(null,
                "WebGPU rendering is unavailable: the rendering backend was built without WebGPU support");
            return null;
        }

        try
        {
            var graphics = new WebGpuPlatformGraphics(options ?? new(), features);
            if (canPresent is null || canPresent((WebGpuDevice)graphics.CreateContext()))
                return graphics;

            graphics.Dispose();
            Logger.TryGet(LogEventLevel.Warning, LogArea)?.Log(null,
                "WebGPU rendering is unavailable: the adapter can't present to the window system");
            return null;
        }
        catch (Exception e)
        {
            Logger.TryGet(LogEventLevel.Error, LogArea)?.Log(null, "Unable to initialize WebGPU rendering: {0}", e);
            return null;
        }
    }

    /// <summary>
    /// Whether the device can present to the surface with the requested color format.
    /// </summary>
    public bool SupportsColorFormat(IntPtr surface, PlatformPixelEncoding encoding) =>
        _firstDevice is { } device && WebGpuSwapchain.SupportsEncoding(device, surface, encoding);

    private WebGpuDevice CreateDevice()
    {
        var device = WebGpuDevice.Create(_options, _features);
        lock (_devices)
        {
            _devices.RemoveAll(static d => !d.TryGetTarget(out _));
            _devices.Add(new(device));
        }

        return device;
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _firstDevice, null)?.Dispose();
        lock (_devices)
        {
            // The renderer still owns the devices it uses and disposes them once it finds them lost.
            foreach (var reference in _devices)
            {
                if (reference.TryGetTarget(out var device))
                    device.MarkLost();
            }

            _devices.Clear();
        }
    }
}
