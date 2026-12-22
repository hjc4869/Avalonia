using System;
using System.Runtime.InteropServices;

namespace Avalonia.WebGpu.Interop;

/// <summary>
/// The part of Dawn's WebGPU C API needed to create a device and present to native surfaces.
/// </summary>
internal static unsafe class WebGpuNativeMethods
{
    private const string Dawn = "webgpu_dawn";

    [DllImport(Dawn)]
    public static extern IntPtr wgpuCreateInstance(WGPUInstanceDescriptor* descriptor);

    [DllImport(Dawn)]
    public static extern WGPUFuture wgpuInstanceRequestAdapter(IntPtr instance, WGPURequestAdapterOptions* options,
        WGPURequestCallbackInfo callbackInfo);

    [DllImport(Dawn)]
    public static extern WGPUWaitStatus wgpuInstanceWaitAny(IntPtr instance, nuint futureCount,
        WGPUFutureWaitInfo* futures, ulong timeoutNs);

    [DllImport(Dawn)]
    public static extern void wgpuInstanceProcessEvents(IntPtr instance);

    [DllImport(Dawn)]
    public static extern IntPtr wgpuInstanceCreateSurface(IntPtr instance, WGPUSurfaceDescriptor* descriptor);

    [DllImport(Dawn)]
    public static extern void wgpuAdapterGetFeatures(IntPtr adapter, WGPUSupportedFeatures* features);

    [DllImport(Dawn)]
    public static extern void wgpuSupportedFeaturesFreeMembers(WGPUSupportedFeatures features);

    [DllImport(Dawn)]
    public static extern WGPUStatus wgpuAdapterGetInfo(IntPtr adapter, WGPUAdapterInfo* info);

    [DllImport(Dawn)]
    public static extern void wgpuAdapterInfoFreeMembers(WGPUAdapterInfo info);

    [DllImport(Dawn)]
    public static extern WGPUStatus wgpuAdapterGetLimits(IntPtr adapter, WGPULimits* limits);

    [DllImport(Dawn)]
    public static extern WGPUFuture wgpuAdapterRequestDevice(IntPtr adapter, WGPUDeviceDescriptor* descriptor,
        WGPURequestCallbackInfo callbackInfo);

    [DllImport(Dawn)]
    public static extern void wgpuAdapterRelease(IntPtr adapter);

    [DllImport(Dawn)]
    public static extern IntPtr wgpuDeviceGetQueue(IntPtr device);

    [DllImport(Dawn)]
    public static extern void wgpuDeviceDestroy(IntPtr device);

    [DllImport(Dawn)]
    public static extern void wgpuDeviceRelease(IntPtr device);

    [DllImport(Dawn)]
    public static extern void wgpuQueueRelease(IntPtr queue);

    [DllImport(Dawn)]
    public static extern WGPUStatus wgpuSurfaceGetCapabilities(IntPtr surface, IntPtr adapter,
        WGPUSurfaceCapabilities* capabilities);

    [DllImport(Dawn)]
    public static extern void wgpuSurfaceCapabilitiesFreeMembers(WGPUSurfaceCapabilities capabilities);

    [DllImport(Dawn)]
    public static extern void wgpuSurfaceConfigure(IntPtr surface, WGPUSurfaceConfiguration* config);

    [DllImport(Dawn)]
    public static extern void wgpuSurfaceUnconfigure(IntPtr surface);

    [DllImport(Dawn)]
    public static extern void wgpuSurfaceGetCurrentTexture(IntPtr surface, WGPUSurfaceTexture* surfaceTexture);

    [DllImport(Dawn)]
    public static extern WGPUStatus wgpuSurfacePresent(IntPtr surface);

    [DllImport(Dawn)]
    public static extern void wgpuSurfaceRelease(IntPtr surface);

    [DllImport(Dawn)]
    public static extern void wgpuTextureRelease(IntPtr texture);
}
