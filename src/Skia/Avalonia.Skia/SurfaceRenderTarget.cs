using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Reactive;
using Avalonia.Platform;
using Avalonia.Skia.Helpers;
using SkiaSharp;

namespace Avalonia.Skia
{
    /// <summary>
    /// Skia render target that writes to a surface.
    /// </summary>
    internal class SurfaceRenderTarget : IDrawableBitmapImpl, IDrawingContextLayerWithRenderContextAffinityImpl,
        IDrawingContextBackdropSnapshotImpl
    {
        private readonly bool _useScaledDrawing;
        private readonly ISkiaSurface _surface;
        private readonly SKCanvas _canvas;
        private readonly bool _disableLcdRendering;
        private readonly GRContext? _grContext;
        private readonly ISkiaGpu? _gpu;
        private readonly SKImageInfo _imageInfo;
        private readonly PlatformSurfaceColorFormat _colorFormat;
        private readonly PlatformSurfaceColorVolume? _preferredColorVolume;

        private class SkiaSurfaceWrapper : ISkiaSurface
        {
            private SKSurface? _surface;

            public SKSurface Surface => _surface ?? throw new ObjectDisposedException(nameof(SkiaSurfaceWrapper));
            public bool CanBlit => false;
            public void Blit(SKCanvas canvas) => throw new NotSupportedException();

            public SkiaSurfaceWrapper(SKSurface surface)
            {
                _surface = surface;
            }

            public void Dispose()
            {
                _surface?.Dispose();
                _surface = null;
            }
        }
        
        /// <summary>
        /// Create new surface render target.
        /// </summary>
        /// <param name="createInfo">Create info.</param>
        public SurfaceRenderTarget(CreateInfo createInfo)
        {
            _useScaledDrawing = createInfo.UseScaledDrawing;
            PixelSize = new PixelSize(createInfo.Width, createInfo.Height);
            Dpi = createInfo.Dpi;

            _disableLcdRendering = createInfo.DisableTextLcdRendering;
            _grContext = createInfo.GrContext;
            _gpu = createInfo.Gpu;
            _colorFormat = createInfo.ColorFormat;
            _preferredColorVolume = createInfo.PreferredColorVolume;

            _imageInfo = MakeImageInfo(PixelSize.Width, PixelSize.Height, createInfo.Format, createInfo.ColorFormat,
                createInfo.PreferredColorVolume);

            ISkiaSurface? surface = null;

            if (!createInfo.DisableManualFbo)
                surface = _gpu?.TryCreateSurface(PixelSize, createInfo.Session);

            if (surface is null)
            {
                if (CreateSurface(createInfo.GrContext, _gpu, PixelSize.Width, PixelSize.Height, createInfo.Format,
                    createInfo.ColorFormat, createInfo.PreferredColorVolume)
                    is { } skSurface)
                {
                    surface = new SkiaSurfaceWrapper(skSurface);
                }
            }

            if (surface?.Surface.Canvas is not { } canvas)
                throw new InvalidOperationException("Failed to create Skia render target surface");

            _surface = surface;
            _canvas = canvas;
        }

        public RenderTargetProperties Properties => new() { ColorFormat = _colorFormat };

        /// <summary>
        /// The backing Skia surface. The drawing context draws into it to refresh a backdrop snapshot.
        /// </summary>
        internal SKSurface Surface => _surface.Surface;

        /// <summary>
        /// Create backing Skia surface.
        /// </summary>
        /// <param name="grContext">Context to create the surface with, if any.</param>
        /// <param name="gpu">GPU.</param>
        /// <param name="width">Width.</param>
        /// <param name="height">Height.</param>
        /// <param name="format">Pixel format.</param>
        /// <param name="colorFormat">Surface color format.</param>
        /// <param name="preferredColorVolume">Preferred color volume for the target surface.</param>
        /// <returns></returns>
        private static SKSurface? CreateSurface(GRContext? grContext, ISkiaGpu? gpu, int width, int height, PixelFormat? format,
            PlatformSurfaceColorFormat colorFormat, PlatformSurfaceColorVolume? preferredColorVolume)
        {
            var imageInfo = MakeImageInfo(width, height, format, colorFormat, preferredColorVolume);
            if (gpu?.GraphiteRecorder != null)
                return gpu.TryCreateOffscreenSurface(imageInfo);
            if (grContext != null)
                return SKSurface.Create(grContext, false, imageInfo, new SKSurfaceProperties(SKPixelGeometry.RgbHorizontal));
            return SKSurface.Create(imageInfo, new SKSurfaceProperties(SKPixelGeometry.RgbHorizontal));
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _canvas.Dispose();
            _surface.Dispose();
        }

        /// <inheritdoc />
        public IDrawingContextImpl CreateDrawingContext()
        {
            _canvas.RestoreToCount(-1);
            _canvas.ResetMatrix();
            
            var createInfo = new DrawingContextImpl.CreateInfo
            {
                Surface = _surface.Surface,
                Dpi = Dpi,
                ScaleDrawingToDpi = _useScaledDrawing,
                DisableSubpixelTextRendering = _disableLcdRendering,
                GrContext = _grContext,
                Gpu = _gpu,
                ColorFormat = _colorFormat,
                PreferredColorVolume = _preferredColorVolume,
            };

            return new DrawingContextImpl(createInfo, Disposable.Create(() => Version++));
        }

        public bool IsCorrupted => _gpu?.IsLost == true;
        /// <inheritdoc />
        public Vector Dpi { get; }

        /// <inheritdoc />
        public PixelSize PixelSize { get; }

        public int Version { get; private set; } = 1;
        
        public void Save(Stream stream, BitmapEncoderOptions options)
        {
            using var image = _gpu?.GraphiteRecorder != null ? ReadPixels() : SnapshotImage();

            ImageSavingHelper.SaveImage(image, stream, options);
        }

        public void Blit(IDrawingContextImpl contextImpl)
        {
            var context = (DrawingContextImpl)contextImpl;

            if (_surface.CanBlit && _colorFormat == context.ColorFormat)
            {
                _surface.Surface.Canvas.Flush();
                _surface.Blit(context.Canvas);
            }
            else
            {
                using var paint = context.ColorFormat.ColorSpace == PlatformColorSpace.Rec2020Pq
                    ? new SKPaint { IsDither = context.ColorFormat.Encoding == PlatformPixelEncoding.Rgba1010102 }
                    : null;
                var oldMatrix = context.Canvas.TotalMatrix;
                try
                {
                    context.Canvas.ResetMatrix();
                    _surface.Surface.Draw(context.Canvas, 0, 0, paint);
                }
                finally
                {
                    context.Canvas.SetMatrix(oldMatrix);
                }
            }
        }

        public bool CanBlit => true;

        /// <inheritdoc />
        public void Draw(DrawingContextImpl context, SKRect sourceRect, SKRect destRect, SKSamplingOptions samplingOptions, SKPaint paint)
        {
            using var image = SnapshotImage();
            context.Canvas.DrawImage(image, sourceRect, destRect, samplingOptions, paint);
        }

        /// <summary>
        /// Create Skia image snapshot from a surface.
        /// </summary>
        /// <returns>Image snapshot.</returns>
        public SKImage SnapshotImage()
        {
            return _surface.Surface.Snapshot();
        }

        /// <summary>
        /// Create image info for given parameters.
        /// </summary>
        /// <param name="width">Width.</param>
        /// <param name="height">Height.</param>
        /// <param name="format">Pixel format.</param>
        /// <param name="colorFormat">Surface color format.</param>
        /// <param name="preferredColorVolume">Preferred color volume for the target surface.</param>
        /// <returns></returns>
        private static SKImageInfo MakeImageInfo(int width, int height, PixelFormat? format,
            PlatformSurfaceColorFormat colorFormat, PlatformSurfaceColorVolume? preferredColorVolume)
        {
            var colorType = colorFormat.ToSkColorType(PixelFormatHelper.ResolveColorType(format));

            return new SKImageInfo(Math.Max(width, 1), Math.Max(height, 1), colorType, SKAlphaType.Premul,
                colorFormat.ToSkColorSpace(preferredColorVolume));
        }

        /// <summary>
        /// Create info of a surface render target.
        /// </summary>
        public struct CreateInfo
        {
            /// <summary>
            /// Width of a render target.
            /// </summary>
            public int Width;

            /// <summary>
            /// Height of a render target.
            /// </summary>
            public int Height;

            /// <summary>
            /// Dpi used when rendering to a surface.
            /// </summary>
            public Vector Dpi;

            /// <summary>
            /// Pixel format of a render target.
            /// </summary>
            public PixelFormat? Format;

            /// <summary>
            /// Pixel encoding and color space of a render target. Defaults to the legacy,
            /// non color managed 8 bit sRGB format.
            /// </summary>
            public PlatformSurfaceColorFormat ColorFormat;

            /// <summary>
            /// Color volume the platform preferred for the top level surface this render target
            /// ultimately ends up in, or null when it can't be determined.
            /// </summary>
            public PlatformSurfaceColorVolume? PreferredColorVolume;

            /// <summary>
            /// Render text without Lcd rendering.
            /// </summary>
            public bool DisableTextLcdRendering;

            /// <summary>
            /// GPU-accelerated context (optional)
            /// </summary>
            public GRContext? GrContext;

            public ISkiaGpu? Gpu;

            public ISkiaGpuRenderSession? Session;

            public bool DisableManualFbo;
            public bool UseScaledDrawing;
        }

        /// <summary>
        /// Copies a Graphite surface, which has no raster image conversion, into system memory.
        /// </summary>
        private SKImage ReadPixels()
        {
            SKImage? image = null;
            _gpu!.RequestReadPixels(_surface.Surface, _imageInfo, _imageInfo.Rect, result => image = result);
            return image ?? throw new NotSupportedException("The surface can't be read back synchronously");
        }

        public bool HasRenderContextAffinity => _grContext != null || _gpu?.GraphiteRecorder != null;
        public IBitmapImpl CreateNonAffinedSnapshot()
        {
            if (!HasRenderContextAffinity)
                throw new InvalidOperationException();
            if (_gpu?.GraphiteRecorder != null)
                return new ImmutableBitmap(ReadPixels());
            using var image = SnapshotImage();
            return new ImmutableBitmap(image.ToRasterImage(true));
        }

        public Task<IBitmapImpl> CreateNonAffinedSnapshotAsync()
        {
            if (_gpu?.GraphiteRecorder == null)
                return Task.FromResult(CreateNonAffinedSnapshot());

            var completion = new TaskCompletionSource<IBitmapImpl>();
            _gpu.RequestReadPixels(_surface.Surface, _imageInfo, _imageInfo.Rect, image =>
            {
                if (image != null)
                    completion.TrySetResult(new ImmutableBitmap(image));
                else
                    completion.TrySetException(new InvalidOperationException("Unable to read back the surface"));
            });
            return completion.Task;
        }
    }
}
