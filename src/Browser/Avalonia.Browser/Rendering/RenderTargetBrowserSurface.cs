using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using Avalonia.Browser.Interop;
using Avalonia.Browser.Skia;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.Rendering.Composition;

namespace Avalonia.Browser.Rendering;

internal class RenderTargetBrowserSurface : BrowserSurface
{
    private readonly BrowserPlatformGraphics _graphics;

    private record InitParams(Compositor Compositor, BrowserPlatformGraphics Graphics);

    private static InitParams CreateCompositor(JSObject jsSurface, Action<bool> reportHdr)
    {
        var targetId = jsSurface.GetPropertyAsInt32("targetId");
        var colorVolume = AvaloniaLocator.Current.GetService<IScreenImpl>() as IPlatformSurfaceColorVolumeFeature;
        var graphics = new BrowserPlatformGraphics(targetId, colorVolume, reportHdr);
        var compositor = new Compositor(BrowserSharedRenderLoop.RenderLoop.Value, graphics);

        return new(compositor, graphics);
    }

    public RenderTargetBrowserSurface(JSObject jsSurface, Action<bool> reportHdr) : this(jsSurface, CreateCompositor(jsSurface, reportHdr))
    {
        
    }

    public override IPlatformRenderSurface[] GetRenderSurfaces()
    {
        if (_graphics.Target is not IPlatformRenderSurface target)
            return [];
        return [target];
    }

    public override void OnSizeChanged(double pixelWidth, double pixelHeight, double dpr)
    {
        _graphics.CanvasSize = (Size: new PixelSize((int)pixelWidth, (int)pixelHeight), Scaling: dpr);
        base.OnSizeChanged(pixelWidth, pixelHeight, dpr);
    }

    private RenderTargetBrowserSurface(JSObject jsSurface, InitParams init) : base(jsSurface, init.Compositor)
    {
        _graphics = init.Graphics;
        _graphics.RedrawRequested += () => Threading.Dispatcher.UIThread.Post(() =>
            Compositor.InvokeServerJobAsync(Compositor.Server.InvalidateAllCompositionTargets));
        base.Initialize();
    }

    class BrowserPlatformGraphics : IPlatformGraphicsWithFeatures, IPlatformGraphicsReadyStateFeature
    {
        private readonly int _targetId;
        private readonly IPlatformSurfaceColorVolumeFeature? _colorVolume;
        private readonly Action<bool> _reportHdr;
        private BrowserRenderTarget? _target;

        public BrowserPlatformGraphics(int targetId, IPlatformSurfaceColorVolumeFeature? colorVolume, Action<bool> reportHdr)
        {
            _colorVolume = colorVolume;
            _targetId = targetId;
            _reportHdr = reportHdr;
        }

        public BrowserRenderTarget? Target
        {
            get
            {
                if (_target is null)
                {
                    _target = BrowserRenderTarget.GetRenderTarget(_targetId, () => CanvasSize,
                        () => _colorVolume?.PreferredColorVolume, () => RedrawRequested?.Invoke());
                    if (_target is { } target)
                        Threading.Dispatcher.UIThread.Post(() => _reportHdr(target.IsHdr));
                }
                return _target;
            }
        }

        public bool IsReady => Target is { IsReady: true } && CanvasSize.Size != default;
        public bool UsesContexts => Target!.PlatformGraphicsContext != null;
        public bool UsesSharedContext => UsesContexts;
        public (PixelSize Size, double Scaling) CanvasSize { get; set; }

        /// <summary>
        /// Raised on the render thread when the canvas lost its contents.
        /// </summary>
        public event Action? RedrawRequested;

        public IPlatformGraphicsContext CreateContext() => throw new NotSupportedException();

        public IPlatformGraphicsContext GetSharedContext() => Target!.PlatformGraphicsContext ??
                                                              throw new NotSupportedException(
                                                                  "This platform graphics instance represents software rendering mode and cant create contexts, you are supposed to query IPlatformGraphicsReadyStateFeature to know this");

        public object? TryGetFeature(Type featureType)
        {
            if (featureType == typeof(IPlatformGraphicsReadyStateFeature))
                return this;
            return null;
        }
    }

    public override void Dispose()
    {
        // Technically this is a hack, but CompositionTarget should be gone at this point too
        var c = Compositor;
        Compositor.InvokeServerJobAsync(() =>
        {
            c.Loop.Remove(c.Server);
        });
        
        base.Dispose();
    }

    public static RenderTargetBrowserSurface Create(JSObject container, IReadOnlyList<BrowserRenderingMode> modes, int topLevelId,
        Action<bool> reportHdr)
    {
        var preferHdr = AvaloniaLocator.Current.GetService<BrowserPlatformOptions>()?.PreferHdr ?? false;
        var js = CanvasHelper.CreateRenderTargetSurface(container, modes.Select(m => (int)m).ToArray(), topLevelId, RenderWorker.WorkerThreadId, preferHdr);
        return new RenderTargetBrowserSurface(js, reportHdr);
    }
}
