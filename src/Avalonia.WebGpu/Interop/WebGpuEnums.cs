using System;

namespace Avalonia.WebGpu.Interop;

// Names and values follow webgpu.h.

internal enum WGPUSType : uint
{
    SurfaceSourceXlibWindow = 0x00000006,
    SurfaceSourceWaylandSurface = 0x00000007,
    DawnTogglesDescriptor = 0x0005000A
}

internal enum WGPUCallbackMode : uint
{
    WaitAnyOnly = 1,
    AllowProcessEvents = 2,
    AllowSpontaneous = 3
}

internal enum WGPUWaitStatus : uint
{
    Success = 1,
    TimedOut = 2,
    Error = 3
}

internal enum WGPUStatus : uint
{
    Success = 1,
    Error = 2
}

internal enum WGPURequestStatus : uint
{
    Success = 1
}

internal enum WGPUInstanceFeatureName : uint
{
    TimedWaitAny = 1,
    MultipleDevicesPerAdapter = 3
}

internal enum WGPUPowerPreference : uint
{
    Undefined = 0,
    LowPower = 1,
    HighPerformance = 2
}

internal enum WGPUFeatureLevel : uint
{
    Undefined = 0,
    Compatibility = 1,
    Core = 2
}

internal enum WGPUBackendType : uint
{
    Undefined = 0,
    Null = 1,
    WebGPU = 2,
    D3D11 = 3,
    D3D12 = 4,
    Metal = 5,
    Vulkan = 6,
    OpenGL = 7,
    OpenGLES = 8
}

internal enum WGPUAdapterType : uint
{
    DiscreteGPU = 1,
    IntegratedGPU = 2,
    CPU = 3,
    Unknown = 4
}

internal enum WGPUErrorType : uint
{
    NoError = 1,
    Validation = 2,
    OutOfMemory = 3,
    Internal = 4,
    Unknown = 5
}

internal enum WGPUDeviceLostReason : uint
{
    Unknown = 1,
    Destroyed = 2,
    CallbackCancelled = 3,
    FailedCreation = 4
}

internal enum WGPUPresentMode : uint
{
    Undefined = 0,
    Fifo = 1,
    FifoRelaxed = 2,
    Immediate = 3,
    Mailbox = 4
}

internal enum WGPUCompositeAlphaMode : uint
{
    Auto = 0,
    Opaque = 1,
    Premultiplied = 2,
    Unpremultiplied = 3,
    Inherit = 4
}

internal enum WGPUSurfaceGetCurrentTextureStatus : uint
{
    SuccessOptimal = 1,
    SuccessSuboptimal = 2,
    Timeout = 3,
    Outdated = 4,
    Lost = 5,
    Error = 6
}

internal enum WGPUTextureFormat : uint
{
    Undefined = 0,
    RGBA8Unorm = 0x16,
    BGRA8Unorm = 0x1B,
    RGB10A2Unorm = 0x1E,
    RGBA16Float = 0x28
}

[Flags]
internal enum WGPUTextureUsage : ulong
{
    None = 0,
    CopySrc = 1,
    CopyDst = 2,
    TextureBinding = 4,
    StorageBinding = 8,
    RenderAttachment = 0x10
}

internal enum WGPUFeatureName : uint
{
    CoreFeaturesAndLimits = 0x01,
    TextureCompressionBC = 0x04,
    TextureCompressionETC2 = 0x06,
    ShaderF16 = 0x0B,
    Float32Filterable = 0x0E,
    DualSourceBlending = 0x11,
    Subgroups = 0x12,
    TextureFormatsTier1 = 0x13,
    DawnInternalUsages = 0x00050000,
    DawnMultiPlanarFormats = 0x00050001,
    DawnNative = 0x00050002,
    TransientAttachments = 0x00050006,
    MSAARenderToSingleSampled = 0x00050007,
    Unorm16TextureFormats = 0x0005000C,
    MultiPlanarFormatExtendedUsages = 0x0005000D,
    MultiPlanarFormatP010 = 0x0005000E,
    FramebufferFetch = 0x00050012,
    BufferMapExtendedUsages = 0x00050013,
    SharedTextureMemoryDmaBuf = 0x0005001F,
    SharedFenceSyncFD = 0x00050027,
    DawnLoadResolveTexture = 0x0005002F,
    DawnPartialLoadResolveTexture = 0x00050030,
    DawnTexelCopyBufferRowAlignment = 0x00050032,
    RenderPassRenderArea = 0x0005003E,
    AdapterPropertiesDrm = 0x0005003F,
    DawnAllowUndefinedLoadStoreOp = 0x00050040
}
