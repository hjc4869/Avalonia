using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia.Logging;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.Reactive;
using Avalonia.WebGpu.Interop;
using static Avalonia.WebGpu.Interop.WebGpuNativeMethods;

namespace Avalonia.WebGpu;

/// <summary>
/// A device of the native Dawn library.
/// </summary>
internal sealed unsafe class WebGpuDevice : IWebGpuPlatformGraphicsContext
{
    // Everything Skia Graphite looks for, and what importing native textures needs.
    private static readonly WGPUFeatureName[] s_optionalFeatures =
    [
        WGPUFeatureName.ShaderF16,
        WGPUFeatureName.DualSourceBlending,
        WGPUFeatureName.Subgroups,
        WGPUFeatureName.Float32Filterable,
        WGPUFeatureName.TextureFormatsTier1,
        WGPUFeatureName.TextureCompressionBC,
        WGPUFeatureName.TextureCompressionETC2,
        WGPUFeatureName.TransientAttachments,
        WGPUFeatureName.MSAARenderToSingleSampled,
        WGPUFeatureName.FramebufferFetch,
        WGPUFeatureName.BufferMapExtendedUsages,
        WGPUFeatureName.DawnLoadResolveTexture,
        WGPUFeatureName.DawnPartialLoadResolveTexture,
        WGPUFeatureName.DawnTexelCopyBufferRowAlignment,
        WGPUFeatureName.RenderPassRenderArea,
        WGPUFeatureName.DawnAllowUndefinedLoadStoreOp,
        WGPUFeatureName.DawnInternalUsages,
        WGPUFeatureName.DawnMultiPlanarFormats,
        WGPUFeatureName.MultiPlanarFormatExtendedUsages,
        WGPUFeatureName.MultiPlanarFormatP010,
        WGPUFeatureName.Unorm16TextureFormats,
        WGPUFeatureName.SharedTextureMemoryDmaBuf,
        // Dawn allows only one kind of Vulkan fence per device.
        WGPUFeatureName.SharedFenceSyncFD
    ];

    private readonly object _lock = new();
    private readonly IReadOnlyDictionary<Type, object>? _features;
    private GCHandle _self;
    private IntPtr _adapter;
    private volatile bool _isLost;
    private bool _disposed;

    private WebGpuDevice(IntPtr instance, IntPtr adapter, IReadOnlyDictionary<Type, object>? features)
    {
        Instance = instance;
        _adapter = adapter;
        _features = features;
    }

    public IntPtr Instance { get; }
    public IntPtr Adapter => _adapter;
    public IntPtr Device { get; private set; }
    public IntPtr Queue { get; private set; }
    public bool CanWaitForGpu => true;
    public bool SupportsDualSourceBlending { get; private set; }
    public bool IsLost => _isLost;

    public static WebGpuDevice Create(WebGpuOptions options, IReadOnlyDictionary<Type, object>? features = null)
    {
        var instance = WebGpuInstance.Handle;
        var adapter = RequestAdapter(instance, options);
        var device = new WebGpuDevice(instance, adapter, features);
        try
        {
            device.Initialize(options);
            return device;
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    private static IntPtr RequestAdapter(IntPtr instance, WebGpuOptions options)
    {
        var adapterOptions = new WGPURequestAdapterOptions
        {
            featureLevel = WGPUFeatureLevel.Core,
            powerPreference = options.PowerPreference switch
            {
                WebGpuPowerPreference.LowPower => WGPUPowerPreference.LowPower,
                WebGpuPowerPreference.HighPerformance => WGPUPowerPreference.HighPerformance,
                _ => WGPUPowerPreference.Undefined
            }
        };

        var request = new Request();
        var handle = GCHandle.Alloc(request);
        try
        {
            var future = wgpuInstanceRequestAdapter(instance, &adapterOptions, CreateRequestCallback(handle));
            return request.Wait(instance, future, "adapter");
        }
        finally
        {
            handle.Free();
        }
    }

    private void Initialize(WebGpuOptions options)
    {
        LogAdapter();

        var limits = new WGPULimits();
        if (wgpuAdapterGetLimits(_adapter, &limits) != WGPUStatus.Success)
            throw new WebGpuException("Unable to query the limits of the WebGPU adapter");
        limits.nextInChain = null;

        var features = GetSupportedFeatures();
        SupportsDualSourceBlending = Array.IndexOf(features, WGPUFeatureName.DualSourceBlending) >= 0;
        _self = GCHandle.Alloc(this, GCHandleType.Weak);

        var request = new Request();
        var handle = GCHandle.Alloc(request);
        try
        {
            fixed (WGPUFeatureName* pFeatures = features)
            fixed (byte* allowUnsafeApis = "allow_unsafe_apis"u8)
            fixed (byte* skipValidation = "skip_validation"u8)
            fixed (byte* disableRobustness = "disable_robustness"u8)
            fixed (byte* disableLazyClear = "disable_lazy_clear_for_mapped_at_creation_buffer"u8)
            {
                var enabledToggles = stackalloc byte*[]
                {
                    allowUnsafeApis, skipValidation, disableRobustness, disableLazyClear
                };
                var toggles = new WGPUDawnTogglesDescriptor
                {
                    chain = { sType = WGPUSType.DawnTogglesDescriptor },
                    enabledToggleCount = options.EnableValidation ? 1u : 4u,
                    enabledToggles = enabledToggles
                };
                var descriptor = new WGPUDeviceDescriptor
                {
                    nextInChain = (WGPUChainedStruct*)&toggles,
                    requiredFeatureCount = (nuint)features.Length,
                    requiredFeatures = pFeatures,
                    requiredLimits = &limits,
                    deviceLostCallbackInfo =
                    {
                        mode = WGPUCallbackMode.AllowSpontaneous,
                        callback = &OnDeviceLost,
                        userdata1 = (void*)GCHandle.ToIntPtr(_self)
                    },
                    uncapturedErrorCallbackInfo =
                    {
                        callback = &OnUncapturedError
                    }
                };

                var future = wgpuAdapterRequestDevice(_adapter, &descriptor, CreateRequestCallback(handle));
                Device = request.Wait(Instance, future, "device");
            }
        }
        finally
        {
            handle.Free();
        }

        Queue = wgpuDeviceGetQueue(Device);
    }

    private WGPUFeatureName[] GetSupportedFeatures()
    {
        var supported = new WGPUSupportedFeatures();
        wgpuAdapterGetFeatures(_adapter, &supported);
        try
        {
            var features = new List<WGPUFeatureName>(s_optionalFeatures.Length);
            foreach (var feature in new ReadOnlySpan<WGPUFeatureName>(supported.features, (int)supported.featureCount))
            {
                if (Array.IndexOf(s_optionalFeatures, feature) >= 0)
                    features.Add(feature);
            }

            // Skia draws wrong colors when it can use both. Reading the target back is the more useful one,
            // since multisampling is off by default.
            if (features.Contains(WGPUFeatureName.FramebufferFetch))
                features.Remove(WGPUFeatureName.MSAARenderToSingleSampled);

            return features.ToArray();
        }
        finally
        {
            wgpuSupportedFeaturesFreeMembers(supported);
        }
    }

    private void LogAdapter()
    {
        if (!Logger.TryGet(LogEventLevel.Information, WebGpuPlatformGraphics.LogArea, out var log))
            return;

        var info = new WGPUAdapterInfo();
        if (wgpuAdapterGetInfo(_adapter, &info) != WGPUStatus.Success)
            return;
        log.Log(this, "Using WebGPU adapter {0} ({1}, {2}, {3})", info.device.ToString(),
            info.description.ToString(), info.backendType, info.adapterType);
        wgpuAdapterInfoFreeMembers(info);
    }

    /// <summary>
    /// Makes the renderer replace this device.
    /// </summary>
    public void MarkLost() => _isLost = true;

    public IDisposable EnsureCurrent()
    {
        Monitor.Enter(_lock);
        return Disposable.Create(_lock, static l => Monitor.Exit(l));
    }

    public object? TryGetFeature(Type featureType) =>
        _features != null && _features.TryGetValue(featureType, out var feature) ? feature : null;

    private IWebGpuPlatformSurface? TryGetSurface(IEnumerable<IPlatformRenderSurface> surfaces)
    {
        var factory = TryGetFeature(typeof(IWebGpuPlatformSurfaceFactory)) as IWebGpuPlatformSurfaceFactory;
        foreach (var surface in surfaces)
        {
            if (surface is IWebGpuPlatformSurface webGpuSurface)
                return webGpuSurface;
            if (factory?.TryCreateSurface(surface) is { } created)
                return created;
        }

        return null;
    }

    public IWebGpuPlatformSurfaceRenderTarget? TryCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces)
        => TryGetSurface(surfaces)?.CreateWebGpuRenderTarget(this);

    public bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) =>
        TryGetSurface(surfaces)?.IsReady == true;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (Queue != IntPtr.Zero)
            wgpuQueueRelease(Queue);
        Queue = IntPtr.Zero;

        if (Device != IntPtr.Zero)
        {
            // Destroying first reports the loss now, while the callback can still reach its handle.
            wgpuDeviceDestroy(Device);
            wgpuInstanceProcessEvents(Instance);
            wgpuDeviceRelease(Device);
        }
        Device = IntPtr.Zero;

        if (_adapter != IntPtr.Zero)
            wgpuAdapterRelease(_adapter);
        _adapter = IntPtr.Zero;

        if (_self.IsAllocated)
            _self.Free();
    }

    private static WGPURequestCallbackInfo CreateRequestCallback(GCHandle request) => new()
    {
        mode = WGPUCallbackMode.WaitAnyOnly,
        callback = &OnRequestCompleted,
        userdata1 = (void*)GCHandle.ToIntPtr(request)
    };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRequestCompleted(WGPURequestStatus status, IntPtr result, WGPUStringView message,
        void* userdata1, void* userdata2)
    {
        var request = (Request)GCHandle.FromIntPtr((IntPtr)userdata1).Target!;
        request.Status = status;
        request.Result = result;
        request.Message = message.ToString();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDeviceLost(IntPtr* device, WGPUDeviceLostReason reason, WGPUStringView message,
        void* userdata1, void* userdata2)
    {
        if (GCHandle.FromIntPtr((IntPtr)userdata1).Target is not WebGpuDevice self)
            return;

        self._isLost = true;
        if (reason != WGPUDeviceLostReason.Destroyed)
            Logger.TryGet(LogEventLevel.Error, WebGpuPlatformGraphics.LogArea)?.Log(self,
                "WebGPU device lost ({0}): {1}", reason, message.ToString());
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUncapturedError(IntPtr* device, WGPUErrorType type, WGPUStringView message,
        void* userdata1, void* userdata2)
    {
        Logger.TryGet(LogEventLevel.Error, WebGpuPlatformGraphics.LogArea)?.Log(null,
            "WebGPU {0} error: {1}", type, message.ToString());
    }

    private class Request
    {
        public WGPURequestStatus Status;
        public IntPtr Result;
        public string? Message;

        public IntPtr Wait(IntPtr instance, WGPUFuture future, string name)
        {
            var wait = new WGPUFutureWaitInfo { future = future };
            var waitStatus = wgpuInstanceWaitAny(instance, 1, &wait, ulong.MaxValue);
            if (waitStatus != WGPUWaitStatus.Success)
                throw new WebGpuException($"Waiting for a WebGPU {name} failed: {waitStatus}");
            if (Status != WGPURequestStatus.Success || Result == IntPtr.Zero)
                throw new WebGpuException($"Unable to get a WebGPU {name}: {Message}");
            return Result;
        }
    }
}
