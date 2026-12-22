using System;
using System.Collections.Generic;
using Avalonia.Vulkan;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using SkiaSharp;

namespace Avalonia.Skia.Vulkan;

internal class VulkanSkiaGpu : ISkiaGpu
{
    // VK_API_VERSION_1_1
    private const uint VulkanApiVersion11 = (1u << 22) | (1u << 12);

    private readonly VulkanSkiaExternalObjectsFeature? _externalObjects;
    public IVulkanPlatformGraphicsContext Vulkan { get; private set; }
    public GRContext GrContext { get; private set; }

    public VulkanSkiaGpu(IVulkanPlatformGraphicsContext vulkan, long? maxResourceBytes, bool? useStencilBuffers)
    {
        Vulkan = vulkan;
        var device = vulkan.Device;
        using (Vulkan.EnsureCurrent())
        {
            IntPtr GetProcAddressWrapper(string name, IntPtr instance, IntPtr device)
            {
                if (device != IntPtr.Zero)
                {
                    var addr = Vulkan.Instance.GetDeviceProcAddress(device, name);
                    if (addr != IntPtr.Zero)
                        return addr;
                }

                if (instance != IntPtr.Zero)
                {
                    var addr = Vulkan.Instance.GetInstanceProcAddress(instance, name);
                    if (addr != IntPtr.Zero)
                        return addr;
                }

                return Vulkan.Instance.GetInstanceProcAddress(IntPtr.Zero, name);
            }

            var ctx = new GRVkBackendContext
            {
                VkInstance = device.Instance.Handle,
                VkPhysicalDevice = device.PhysicalDeviceHandle,
                VkDevice = device.Handle,
                VkQueue = device.MainQueueHandle,
                GraphicsQueueIndex = device.GraphicsQueueFamilyIndex,
                // Skia needs Vulkan 1.1, which instances are created with by default. It would otherwise look
                // for the functions of the newest version the loader supports.
                MaxAPIVersion = VulkanApiVersion11,
                GetProcedureAddress = GetProcAddressWrapper
            };

            var avoidStencilBuffers = SkiaOptions.ShouldAvoidStencilBuffers(useStencilBuffers);
            
            GrContext = GRContext.CreateVulkan(ctx, new GRContextOptions { AvoidStencilBuffers = avoidStencilBuffers }) ??
                         throw new VulkanException("Unable to create GrContext from IVulkanDevice");
            
            if (maxResourceBytes.HasValue)
                GrContext.SetResourceCacheLimit(maxResourceBytes.Value);
        }

        if (vulkan.TryGetFeature<IVulkanContextExternalObjectsFeature>(out var externalObjects))
            _externalObjects = new VulkanSkiaExternalObjectsFeature(this, vulkan, externalObjects);
    }
    
    public void Dispose()
    {
        if (Vulkan.IsLost)
        {
            GrContext.AbandonContext();
            GrContext.Dispose();
        }
        else
            // Releasing resources does vkQueueWaitIdle and destroys API objects,
            // both of which require external synchronization, i. e. the device lock
            using (Vulkan.EnsureCurrent())
            {
                GrContext.AbandonContext(true);
                GrContext.Dispose();
            }
        Vulkan.Dispose();
    }

    public object? TryGetFeature(Type featureType)
    {
        if (featureType == typeof(IExternalObjectsRenderInterfaceContextFeature))
            return _externalObjects;
        return null;
    }

    public bool IsLost => Vulkan.IsLost;

    public IPlatformGraphicsContext? PlatformGraphicsContext => Vulkan;

    public IDisposable EnsureCurrent() => Vulkan.EnsureCurrent();
    
    
    public ISkiaGpuRenderTarget TryCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces)
    {
        var target = Vulkan.CreateRenderTarget(surfaces);
        return new VulkanSkiaRenderTarget(this, target);
    }

    public bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces)
    {
        var factory = Vulkan.TryGetFeature<IVulkanKhrSurfacePlatformSurfaceFactory>();
        foreach (var surface in surfaces)
        {
            if (surface is IVulkanKhrSurfacePlatformSurface
                || surface is IVulkanRenderTargetPlatformSurface
                || (factory?.CanRenderToSurface(Vulkan, surface) == true))
            {
                return surface.IsReady;
            }
        }

        return false;
    }

    
    public ISkiaSurface? TryCreateSurface(PixelSize size, ISkiaGpuRenderSession? session) => null;

    public IScopedResource<GRContext> TryGetGrContext() =>
        ScopedResource<GRContext>.Create(GrContext, EnsureCurrent().Dispose);
}
