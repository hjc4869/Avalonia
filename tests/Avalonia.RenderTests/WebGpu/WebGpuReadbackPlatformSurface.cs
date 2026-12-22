using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Platform;
using Avalonia.WebGpu;
using Avalonia.WebGpu.Interop;

namespace Avalonia.Skia.RenderTests;

/// <summary>
/// Provides WebGPU platform graphics when Skia was built with Dawn. The native libraries are not part of the
/// regular test dependencies.
/// </summary>
internal static class WebGpuTestRenderer
{
    private static readonly Lazy<IPlatformGraphics> s_graphics = new(() =>
        WebGpuPlatformGraphics.TryCreate(new WebGpuOptions { EnableValidation = true })
        ?? throw new InvalidOperationException("Unable to create WebGPU platform graphics"));

    public static bool Enabled { get; } =
        Environment.GetEnvironmentVariable("AVALONIA_RENDER_TESTS_ENABLE_WEBGPU") == "1";

    public static IPlatformGraphics Graphics => s_graphics.Value;
}

/// <summary>
/// An offscreen WebGPU surface that renders into a texture and reads the pixels back into a writeable
/// bitmap at the end of each rendering session.
/// </summary>
internal sealed unsafe class WebGpuReadbackPlatformSurface(IWriteableBitmapImpl bitmap, double scaling)
    : IWebGpuPlatformSurface
{
    public IWebGpuPlatformSurfaceRenderTarget CreateWebGpuRenderTarget(IWebGpuPlatformGraphicsContext context) =>
        new RenderTarget(context, bitmap, scaling);

    private sealed class RenderTarget(IWebGpuPlatformGraphicsContext context, IWriteableBitmapImpl bitmap, double scaling)
        : IWebGpuPlatformSurfaceRenderTarget
    {
        public IWebGpuPlatformSurfaceRenderingSession BeginDraw(IRenderTarget.RenderTargetSceneInfo sceneInfo) =>
            new Session(context, bitmap, scaling);

        public void Dispose()
        {
        }
    }

    private sealed class Session : IWebGpuPlatformSurfaceRenderingSession
    {
        private readonly IWebGpuPlatformGraphicsContext _context;
        private readonly IWriteableBitmapImpl _bitmap;

        public Session(IWebGpuPlatformGraphicsContext context, IWriteableBitmapImpl bitmap, double scaling)
        {
            _context = context;
            _bitmap = bitmap;
            Scaling = scaling;

            var descriptor = new WGPUTextureDescriptor
            {
                usage = WGPUTextureUsage.RenderAttachment | WGPUTextureUsage.TextureBinding |
                        WGPUTextureUsage.CopySrc | WGPUTextureUsage.CopyDst,
                dimension = 2,
                width = (uint)Size.Width,
                height = (uint)Size.Height,
                depthOrArrayLayers = 1,
                format = WGPUTextureFormat.RGBA8Unorm,
                mipLevelCount = 1,
                sampleCount = 1
            };
            Texture = wgpuDeviceCreateTexture(context.Device, &descriptor);
        }

        public IntPtr Texture { get; }
        public PixelSize Size => _bitmap.PixelSize;
        public double Scaling { get; }
        public bool IsBgra => false;

        public void Dispose()
        {
            var bytesPerRow = (Size.Width * 4 + 255) & ~255;
            var bytes = (nuint)(bytesPerRow * Size.Height);
            var bufferDescriptor = new WGPUBufferDescriptor { usage = BufferUsageMapRead | BufferUsageCopyDst, size = bytes };
            var buffer = wgpuDeviceCreateBuffer(_context.Device, &bufferDescriptor);

            var encoder = wgpuDeviceCreateCommandEncoder(_context.Device, null);
            var source = new WGPUTexelCopyTextureInfo { texture = Texture, aspect = 1 };
            var destination = new WGPUTexelCopyBufferInfo
            {
                bytesPerRow = (uint)bytesPerRow,
                rowsPerImage = (uint)Size.Height,
                buffer = buffer
            };
            var extent = stackalloc uint[] { (uint)Size.Width, (uint)Size.Height, 1 };
            wgpuCommandEncoderCopyTextureToBuffer(encoder, &source, &destination, extent);
            var commands = wgpuCommandEncoderFinish(encoder, null);
            wgpuQueueSubmit(_context.Queue, 1, &commands);
            wgpuCommandBufferRelease(commands);
            wgpuCommandEncoderRelease(encoder);

            var mapStatus = 0u;
            var wait = new WGPUFutureWaitInfo
            {
                future = wgpuBufferMapAsync(buffer, MapModeRead, 0, bytes, new WGPUBufferMapCallbackInfo
                {
                    mode = WGPUCallbackMode.WaitAnyOnly,
                    callback = &OnMapped,
                    userdata1 = &mapStatus
                })
            };
            WebGpuNativeMethods.wgpuInstanceWaitAny(_context.Instance, 1, &wait, ulong.MaxValue);
            if (mapStatus != MapStatusSuccess)
                throw new WebGpuException($"Unable to read back the texture: {mapStatus}");

            var pixels = (byte*)wgpuBufferGetConstMappedRange(buffer, 0, bytes);
            using (var framebuffer = _bitmap.Lock())
            {
                for (var y = 0; y < Size.Height; y++)
                    Buffer.MemoryCopy(pixels + y * bytesPerRow, (byte*)framebuffer.Address + y * framebuffer.RowBytes,
                        framebuffer.RowBytes, Size.Width * 4);
            }

            wgpuBufferUnmap(buffer);
            wgpuBufferRelease(buffer);
            WebGpuNativeMethods.wgpuTextureRelease(Texture);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnMapped(uint status, WGPUStringView message, void* userdata1, void* userdata2) =>
            *(uint*)userdata1 = status;
    }

    private const ulong BufferUsageMapRead = 1;
    private const ulong BufferUsageCopyDst = 8;
    private const ulong MapModeRead = 1;
    private const uint MapStatusSuccess = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WGPUTextureDescriptor
    {
        public WGPUChainedStruct* nextInChain;
        public WGPUStringView label;
        public WGPUTextureUsage usage;
        public uint dimension;
        public uint width;
        public uint height;
        public uint depthOrArrayLayers;
        public WGPUTextureFormat format;
        public uint mipLevelCount;
        public uint sampleCount;
        public nuint viewFormatCount;
        public WGPUTextureFormat* viewFormats;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WGPUBufferDescriptor
    {
        public WGPUChainedStruct* nextInChain;
        public WGPUStringView label;
        public ulong usage;
        public ulong size;
        public uint mappedAtCreation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WGPUTexelCopyTextureInfo
    {
        public IntPtr texture;
        public uint mipLevel;
        public uint originX;
        public uint originY;
        public uint originZ;
        public uint aspect;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WGPUTexelCopyBufferInfo
    {
        public ulong offset;
        public uint bytesPerRow;
        public uint rowsPerImage;
        public IntPtr buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WGPUBufferMapCallbackInfo
    {
        public WGPUChainedStruct* nextInChain;
        public WGPUCallbackMode mode;
        public delegate* unmanaged[Cdecl]<uint, WGPUStringView, void*, void*, void> callback;
        public void* userdata1;
        public void* userdata2;
    }

    private const string Dawn = "webgpu_dawn";

    [DllImport(Dawn)]
    private static extern IntPtr wgpuDeviceCreateTexture(IntPtr device, WGPUTextureDescriptor* descriptor);

    [DllImport(Dawn)]
    private static extern IntPtr wgpuDeviceCreateBuffer(IntPtr device, WGPUBufferDescriptor* descriptor);

    [DllImport(Dawn)]
    private static extern IntPtr wgpuDeviceCreateCommandEncoder(IntPtr device, void* descriptor);

    [DllImport(Dawn)]
    private static extern void wgpuCommandEncoderCopyTextureToBuffer(IntPtr encoder, WGPUTexelCopyTextureInfo* source,
        WGPUTexelCopyBufferInfo* destination, uint* copySize);

    [DllImport(Dawn)]
    private static extern IntPtr wgpuCommandEncoderFinish(IntPtr encoder, void* descriptor);

    [DllImport(Dawn)]
    private static extern void wgpuCommandEncoderRelease(IntPtr encoder);

    [DllImport(Dawn)]
    private static extern void wgpuCommandBufferRelease(IntPtr commands);

    [DllImport(Dawn)]
    private static extern void wgpuQueueSubmit(IntPtr queue, nuint count, IntPtr* commands);

    [DllImport(Dawn)]
    private static extern WGPUFuture wgpuBufferMapAsync(IntPtr buffer, ulong mode, nuint offset, nuint size,
        WGPUBufferMapCallbackInfo callbackInfo);

    [DllImport(Dawn)]
    private static extern void* wgpuBufferGetConstMappedRange(IntPtr buffer, nuint offset, nuint size);

    [DllImport(Dawn)]
    private static extern void wgpuBufferUnmap(IntPtr buffer);

    [DllImport(Dawn)]
    private static extern void wgpuBufferRelease(IntPtr buffer);
}
