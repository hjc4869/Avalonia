using System;
using Avalonia.Metal;
using Avalonia.Platform;
using CoreAnimation;
using Metal;

namespace Avalonia.iOS.Metal;

internal class MetalDrawingSession : IMetalPlatformSurfaceRenderingSession
{
    private readonly MetalDevice _device;
    private readonly ICAMetalDrawable _drawable;
    private readonly IMTLTexture _texture;

    public MetalDrawingSession(MetalDevice device, ICAMetalDrawable drawable, PixelSize size, double scaling,
        PlatformSurfaceColorFormat colorFormat, PlatformSurfaceColorVolume? colorVolume)
    {
        _device = device;
        _drawable = drawable;
        Size = size;
        Scaling = scaling;
        ColorFormat = colorFormat;
        PreferredColorVolume = colorVolume;
        _texture = _drawable.Texture;
        Texture = _texture.Handle;
    }

    public void Dispose()
    {
        try
        {
            using var buffer = _device.Queue.CommandBuffer()!;
            buffer.PresentDrawable(_drawable);
            buffer.Commit();
        }
        finally
        {
            // Release now: on the finalizer thread the drawable autoreleases its layer into a pool that never drains.
            _texture.Dispose();
            _drawable.Dispose();
        }
    }

    public IntPtr Texture { get; }
    public PixelSize Size { get; }

    public double Scaling { get; }

    public bool IsYFlipped => false;

    public PlatformSurfaceColorFormat ColorFormat { get; }

    public PlatformSurfaceColorVolume? PreferredColorVolume { get; }
}
