using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Avalonia.WebGpu.Interop;

// Layouts follow webgpu.h of the Dawn revision the native library is built from.

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUStringView
{
    public byte* data;
    public nuint length;

    public override string ToString()
    {
        if (data == null)
            return string.Empty;
        return length == nuint.MaxValue
            ? Marshal.PtrToStringUTF8((IntPtr)data) ?? string.Empty
            : Encoding.UTF8.GetString(data, checked((int)length));
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUChainedStruct
{
    public WGPUChainedStruct* next;
    public WGPUSType sType;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUFuture
{
    public ulong id;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUFutureWaitInfo
{
    public WGPUFuture future;
    public uint completed;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUInstanceDescriptor
{
    public WGPUChainedStruct* nextInChain;
    public nuint requiredFeatureCount;
    public WGPUInstanceFeatureName* requiredFeatures;
    public WGPUInstanceLimits* requiredLimits;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUInstanceLimits
{
    public WGPUChainedStruct* nextInChain;
    public nuint timedWaitAnyMaxCount;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPURequestAdapterOptions
{
    public WGPUChainedStruct* nextInChain;
    public WGPUFeatureLevel featureLevel;
    public WGPUPowerPreference powerPreference;
    public uint forceFallbackAdapter;
    public WGPUBackendType backendType;
    public IntPtr compatibleSurface;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPURequestCallbackInfo
{
    public WGPUChainedStruct* nextInChain;
    public WGPUCallbackMode mode;
    public delegate* unmanaged[Cdecl]<WGPURequestStatus, IntPtr, WGPUStringView, void*, void*, void> callback;
    public void* userdata1;
    public void* userdata2;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUAdapterInfo
{
    public WGPUChainedStruct* nextInChain;
    public WGPUStringView vendor;
    public WGPUStringView architecture;
    public WGPUStringView device;
    public WGPUStringView description;
    public WGPUBackendType backendType;
    public WGPUAdapterType adapterType;
    public uint vendorID;
    public uint deviceID;
    public uint subgroupMinSize;
    public uint subgroupMaxSize;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSupportedFeatures
{
    public nuint featureCount;
    public WGPUFeatureName* features;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUQueueDescriptor
{
    public WGPUChainedStruct* nextInChain;
    public WGPUStringView label;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUDeviceLostCallbackInfo
{
    public WGPUChainedStruct* nextInChain;
    public WGPUCallbackMode mode;
    public delegate* unmanaged[Cdecl]<IntPtr*, WGPUDeviceLostReason, WGPUStringView, void*, void*, void> callback;
    public void* userdata1;
    public void* userdata2;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUUncapturedErrorCallbackInfo
{
    public WGPUChainedStruct* nextInChain;
    public delegate* unmanaged[Cdecl]<IntPtr*, WGPUErrorType, WGPUStringView, void*, void*, void> callback;
    public void* userdata1;
    public void* userdata2;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUDeviceDescriptor
{
    public WGPUChainedStruct* nextInChain;
    public WGPUStringView label;
    public nuint requiredFeatureCount;
    public WGPUFeatureName* requiredFeatures;
    public WGPULimits* requiredLimits;
    public WGPUQueueDescriptor defaultQueue;
    public WGPUDeviceLostCallbackInfo deviceLostCallbackInfo;
    public WGPUUncapturedErrorCallbackInfo uncapturedErrorCallbackInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPULimits
{
    public WGPUChainedStruct* nextInChain;
    public uint maxTextureDimension1D;
    public uint maxTextureDimension2D;
    public uint maxTextureDimension3D;
    public uint maxTextureArrayLayers;
    public uint maxBindGroups;
    public uint maxBindGroupsPlusVertexBuffers;
    public uint maxBindingsPerBindGroup;
    public uint maxDynamicUniformBuffersPerPipelineLayout;
    public uint maxDynamicStorageBuffersPerPipelineLayout;
    public uint maxSampledTexturesPerShaderStage;
    public uint maxSamplersPerShaderStage;
    public uint maxStorageBuffersPerShaderStage;
    public uint maxStorageTexturesPerShaderStage;
    public uint maxUniformBuffersPerShaderStage;
    public ulong maxUniformBufferBindingSize;
    public ulong maxStorageBufferBindingSize;
    public uint minUniformBufferOffsetAlignment;
    public uint minStorageBufferOffsetAlignment;
    public uint maxVertexBuffers;
    public ulong maxBufferSize;
    public uint maxVertexAttributes;
    public uint maxVertexBufferArrayStride;
    public uint maxInterStageShaderVariables;
    public uint maxColorAttachments;
    public uint maxColorAttachmentBytesPerSample;
    public uint maxComputeWorkgroupStorageSize;
    public uint maxComputeInvocationsPerWorkgroup;
    public uint maxComputeWorkgroupSizeX;
    public uint maxComputeWorkgroupSizeY;
    public uint maxComputeWorkgroupSizeZ;
    public uint maxComputeWorkgroupsPerDimension;
    public uint maxImmediateSize;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUDawnTogglesDescriptor
{
    public WGPUChainedStruct chain;
    public nuint enabledToggleCount;
    public byte** enabledToggles;
    public nuint disabledToggleCount;
    public byte** disabledToggles;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSurfaceDescriptor
{
    public WGPUChainedStruct* nextInChain;
    public WGPUStringView label;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUSurfaceSourceWaylandSurface
{
    public WGPUChainedStruct chain;
    public IntPtr display;
    public IntPtr surface;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUSurfaceSourceXlibWindow
{
    public WGPUChainedStruct chain;
    public IntPtr display;
    public ulong window;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSurfaceConfiguration
{
    public WGPUChainedStruct* nextInChain;
    public IntPtr device;
    public WGPUTextureFormat format;
    public WGPUTextureUsage usage;
    public uint width;
    public uint height;
    public nuint viewFormatCount;
    public WGPUTextureFormat* viewFormats;
    public WGPUCompositeAlphaMode alphaMode;
    public WGPUPresentMode presentMode;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSurfaceCapabilities
{
    public WGPUChainedStruct* nextInChain;
    public WGPUTextureUsage usages;
    public nuint formatCount;
    public WGPUTextureFormat* formats;
    public nuint presentModeCount;
    public WGPUPresentMode* presentModes;
    public nuint alphaModeCount;
    public WGPUCompositeAlphaMode* alphaModes;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSurfaceTexture
{
    public WGPUChainedStruct* nextInChain;
    public IntPtr texture;
    public WGPUSurfaceGetCurrentTextureStatus status;
}
