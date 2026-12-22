using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Logging;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.WebGpu;
using SkiaSharp;

namespace Avalonia.Skia.WebGpu;

/// <summary>
/// Draws with Skia Graphite on a WebGPU device.
/// </summary>
internal sealed class WebGpuSkiaGpu : ISkiaGpu
{
    // Graphite keeps glyph atlases, gradients and intermediate textures in this budget. Below it, textures
    // that every frame needs would be recreated each time.
    private const long MinimumBudgetBytes = 96 * 1024 * 1024;
    private const int CleanupIntervalFrames = 120;

    private static readonly TimeSpan s_maxResourceIdleTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_readPixelsTimeout = TimeSpan.FromSeconds(5);

    // See Dispose.
    private static readonly List<SKGraphiteContext> s_abandonedContexts = new();

    private readonly IWebGpuPlatformGraphicsContext _webGpu;
    private readonly SKGraphiteContext _context;
    private readonly SKGraphiteRecorder _recorder;
    private readonly GraphiteImageCache _imageCache;
    private int _framesSinceCleanup;
    private bool _disposed;

    public WebGpuSkiaGpu(IWebGpuPlatformGraphicsContext webGpu, long? maxResourceBytes, bool? useStencilBuffers)
    {
        _webGpu = webGpu;
        SurfaceProperties = new SKSurfaceProperties(webGpu.SupportsDualSourceBlending
            ? SKPixelGeometry.RgbHorizontal
            : SKPixelGeometry.Unknown);
        using (webGpu.EnsureCurrent())
        {
            using var backendContext = new SKGraphiteDawnBackendContext
            {
                WgpuInstance = webGpu.Instance,
                WgpuDevice = webGpu.Device,
                WgpuQueue = webGpu.Queue
            };
            var budget = maxResourceBytes is { } bytes ? Math.Max(bytes, MinimumBudgetBytes) : -1;
            _context = SKGraphiteContext.CreateDawn(backendContext, new SKGraphiteContextOptions
            {
                GpuBudgetInBytes = budget,
                // A single sample makes Graphite cache analytically antialiased path masks. Multisampling
                // follows the option that also enables it for the other backends, 0 being Skia's default.
                InternalMultisampleCount = SkiaOptions.ShouldAvoidStencilBuffers(useStencilBuffers) ? 1 : 0,
                RequireOrderedRecordings = true
            }) ?? throw new WebGpuException("Unable to create a Skia Graphite context from the WebGPU device");

            _imageCache = new GraphiteImageCache(budget > 0 ? budget : _context.MaxBudgetedBytes);
            _recorder = _context.CreateRecorder(budget, _imageCache.FindOrCreate, _imageCache.Dispose)
                        ?? throw new WebGpuException("Unable to create a Skia Graphite recorder");
        }
    }

    public IPlatformGraphicsContext? PlatformGraphicsContext => _webGpu;

    public SKGraphiteRecorder GraphiteRecorder => _recorder;

    public bool IsLost => _webGpu.IsLost || _context.IsDeviceLost;

    public IDisposable EnsureCurrent() => _webGpu.EnsureCurrent();

    public object? TryGetFeature(Type featureType) => null;

    public IScopedResource<GRContext>? TryGetGrContext() => null;

    public ISkiaSurface? TryCreateSurface(PixelSize size, ISkiaGpuRenderSession? session) => null;

    /// <summary>
    /// Without dual source blending, every subpixel antialiased glyph run would interrupt the render pass to
    /// copy the target, so such devices use grayscale antialiasing.
    /// </summary>
    public SKSurfaceProperties SurfaceProperties { get; }

    public SKSurface? TryCreateOffscreenSurface(SKImageInfo info)
    {
        using (EnsureCurrent())
            return SKSurface.Create(_recorder, info, false, SurfaceProperties);
    }

    public ISkiaGpuRenderTarget? TryCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) =>
        _webGpu.TryCreateRenderTarget(surfaces) is { } target ? new WebGpuSkiaRenderTarget(this, target) : null;

    public bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) =>
        _webGpu.IsReadyToCreateRenderTarget(surfaces);

    /// <summary>
    /// Submits everything recorded so far to the queue of the device.
    /// </summary>
    public void Flush()
    {
        using (_webGpu.EnsureCurrent())
        {
            using (var recording = _recorder.Snap())
            {
                // Without a recording the draws are lost, but the context stays usable for the next frame.
                var status = recording is null
                    ? SKGraphiteInsertStatus.InvalidRecording
                    : _context.InsertRecording(recording);
                if (status != SKGraphiteInsertStatus.Success)
                    Logger.TryGet(LogEventLevel.Error, "Skia")?.Log(this,
                        "Unable to insert a Graphite recording: {0}", status);
            }

            _context.Submit();
        }
    }

    /// <summary>
    /// Releases resources that recent frames haven't used.
    /// </summary>
    public void EndFrame()
    {
        using (_webGpu.EnsureCurrent())
        {
            _imageCache.EndFrame();
            _context.CheckAsyncWorkCompletion();
            if (++_framesSinceCleanup < CleanupIntervalFrames)
                return;
            _framesSinceCleanup = 0;
            _context.PerformDeferredCleanup(s_maxResourceIdleTime);
        }
    }

    public void RequestReadPixels(SKSurface surface, SKImageInfo info, SKRectI source, Action<SKImage?> completed)
    {
        using (_webGpu.EnsureCurrent())
        {
            Flush();

            var start = Stopwatch.GetTimestamp();
            var isCompleted = false;
            // The first call wins, so that a timed out or lost readback is reported as well.
            void Complete(SKImage? image)
            {
                if (isCompleted)
                    image?.Dispose();
                else
                {
                    isCompleted = true;
                    completed(image);
                }
            }

            _context.RequestReadPixels(surface, info, source, result => Complete(result?.ToImage()));

            if (!_webGpu.CanWaitForGpu)
            {
                _context.Submit();
                _ = CompleteAsync();
                return;
            }

            // The pixels become available after the GPU work, once their buffer is mapped.
            _context.Submit(new SKGraphiteSubmitInfo { Sync = true });
            var spin = new SpinWait();
            while (!isCompleted && !IsLost && Stopwatch.GetElapsedTime(start) < s_readPixelsTimeout)
            {
                _context.CheckAsyncWorkCompletion();
                spin.SpinOnce();
            }

            Complete(null);

            // Frames also complete readbacks, but none may be due.
            async Task CompleteAsync()
            {
                while (!isCompleted && !_disposed && !IsLost && Stopwatch.GetElapsedTime(start) < s_readPixelsTimeout)
                {
                    await Task.Delay(1);
                    if (!_disposed)
                        _context.CheckAsyncWorkCompletion();
                }

                Complete(null);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        using (_webGpu.EnsureCurrent())
        {
            _recorder.Dispose();
            if (_webGpu.CanWaitForGpu)
                _context.Dispose();
            else
            {
                // Skia terminates the process when a context that can't wait is destroyed with unfinished GPU
                // work, which there is no way to check for. This only happens after losing a device, so keep
                // the context alive, which also prevents its finalization.
                lock (s_abandonedContexts)
                    s_abandonedContexts.Add(_context);
            }
        }
        _webGpu.Dispose();
    }
}
