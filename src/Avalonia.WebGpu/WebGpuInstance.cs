using System;
using Avalonia.WebGpu.Interop;

namespace Avalonia.WebGpu;

/// <summary>
/// The Dawn instance shared by every device and surface of the process.
/// </summary>
internal static unsafe class WebGpuInstance
{
    private static readonly Lazy<IntPtr> s_handle = new(Create);

    public static IntPtr Handle => s_handle.Value;

    private static IntPtr Create()
    {
        // Timed waits make it possible to block until an adapter or device request completes.
        var features = stackalloc WGPUInstanceFeatureName[]
        {
            WGPUInstanceFeatureName.TimedWaitAny,
            WGPUInstanceFeatureName.MultipleDevicesPerAdapter
        };
        fixed (byte* allowUnsafeApis = "allow_unsafe_apis"u8)
        {
            var enabledToggle = allowUnsafeApis;
            var toggles = new WGPUDawnTogglesDescriptor
            {
                chain = { sType = WGPUSType.DawnTogglesDescriptor },
                enabledToggleCount = 1,
                enabledToggles = &enabledToggle
            };
            var descriptor = new WGPUInstanceDescriptor
            {
                nextInChain = (WGPUChainedStruct*)&toggles,
                requiredFeatureCount = 2,
                requiredFeatures = features
            };
            var instance = WebGpuNativeMethods.wgpuCreateInstance(&descriptor);
            return instance != IntPtr.Zero
                ? instance
                : throw new WebGpuException("Unable to create a WebGPU instance");
        }
    }

    public static IntPtr CreateWaylandSurface(IntPtr display, IntPtr surface)
    {
        var source = new WGPUSurfaceSourceWaylandSurface
        {
            chain = { sType = WGPUSType.SurfaceSourceWaylandSurface },
            display = display,
            surface = surface
        };
        return CreateSurface(&source.chain);
    }

    public static IntPtr CreateXlibSurface(IntPtr display, IntPtr window)
    {
        var source = new WGPUSurfaceSourceXlibWindow
        {
            chain = { sType = WGPUSType.SurfaceSourceXlibWindow },
            display = display,
            window = (ulong)window
        };
        return CreateSurface(&source.chain);
    }

    private static IntPtr CreateSurface(WGPUChainedStruct* source)
    {
        var descriptor = new WGPUSurfaceDescriptor { nextInChain = source };
        var surface = WebGpuNativeMethods.wgpuInstanceCreateSurface(Handle, &descriptor);
        return surface != IntPtr.Zero ? surface : throw new WebGpuException("Unable to create a WebGPU surface");
    }
}
