using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Platform;
using static Avalonia.OpenGL.Egl.EglConsts;
namespace Avalonia.OpenGL.Egl;

internal static class EglDisplayUtils
{
    internal const double ScRgbReferenceWhiteNits = 80;
    internal const double ScRgbMaximumNits = 10000;

    public static IntPtr CreateDisplay(EglDisplayCreationOptions options)
    {
        var egl = options.Egl ?? new EglInterface();
        var display = IntPtr.Zero;
        if (options.PlatformType == null)
        {
            if (display == IntPtr.Zero)
                display = egl.GetDisplay(IntPtr.Zero);
        }
        else
        {
            if (!egl.IsGetPlatformDisplayExtAvailable)
                throw new OpenGlException("eglGetPlatformDisplayEXT is not supported by libegl");

            display = egl.GetPlatformDisplayExt(options.PlatformType.Value, options.PlatformDisplay,
                options.PlatformDisplayAttrs);
        }

        if (display == IntPtr.Zero)
            throw OpenGlException.GetFormattedException("eglGetDisplay", egl);
        return display;
    }

    // Enumerates every config matching the attribute list and lets the probe callback pick one (or simply
    // takes the first one if no probe is supplied).
    private static IntPtr? ChooseConfigWithProbe(EglInterface egl, IntPtr display, int[] attribs,
        EglConfigProbeCallback? probe)
    {
        if (!egl.ChooseConfigs(display, attribs, null, 0, out var numConfigs) || numConfigs == 0)
            return null;

        var configs = new IntPtr[numConfigs];
        if (!egl.ChooseConfigs(display, attribs, configs, configs.Length, out numConfigs) || numConfigs == 0)
            return null;
        if (numConfigs != configs.Length)
            Array.Resize(ref configs, numConfigs);

        if (probe == null)
            return configs[0];

        return probe(egl, display, configs);
    }

    public static EglConfigInfo InitializeAndGetConfig(EglInterface egl, IntPtr display,
        IEnumerable<GlVersion>? versions, EglConfigProbeCallback? probeConfig = null,
        bool allowPbufferOnlyConfigs = false,
        IReadOnlyList<EglColorBufferFormat>? colorBufferFormats = null,
        bool useEglWindowSurfaceColorSpace = false)
    {
        if (!egl.Initialize(display, out _, out _))
            throw OpenGlException.GetFormattedException("eglInitialize", egl);

        // TODO: AvaloniaLocator.Current.GetService<AngleOptions>()?.GlProfiles
        versions ??= new[]
        {
            new GlVersion(GlProfileType.OpenGLES, 3, 0),
            new GlVersion(GlProfileType.OpenGLES, 2, 0)
        };

        var cfgs = versions
            .Select(x =>
            {
                if (x.Type == GlProfileType.OpenGLES)
                {
                    var typeBit = EGL_OPENGL_ES3_BIT;

                    switch (x.Major)
                    {
                        case 2:
                            typeBit = EGL_OPENGL_ES2_BIT;
                            break;

                        case 1:
                            typeBit = EGL_OPENGL_ES_BIT;
                            break;
                    }

                    return new
                    {
                        Attributes = new[]
                        {
                            EGL_CONTEXT_MAJOR_VERSION, x.Major,
                            EGL_CONTEXT_MINOR_VERSION, x.Minor,
                            EGL_NONE
                        },
                        Api = EGL_OPENGL_ES_API,
                        RenderableTypeBit = typeBit,
                        Version = x
                    };
                }
                else
                {
                    var attrs = (x.Major > 3 || (x.Major == 3 && x.Minor >= 2))
                        ? new[]
                        {
                            EGL_CONTEXT_MAJOR_VERSION, x.Major,
                            EGL_CONTEXT_MINOR_VERSION, x.Minor,
                            EGL_CONTEXT_OPENGL_PROFILE_MASK,
                            x.IsCompatibilityProfile
                                ? EGL_CONTEXT_OPENGL_COMPATIBILITY_PROFILE_BIT
                                : EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT,
                            EGL_NONE
                        }
                        : new[]
                        {
                            EGL_CONTEXT_MAJOR_VERSION, x.Major,
                            EGL_CONTEXT_MINOR_VERSION, x.Minor,
                            EGL_NONE
                        };

                    return new
                    {
                        Attributes = attrs,
                        Api = EGL_OPENGL_API,
                        RenderableTypeBit = EGL_OPENGL_BIT,
                        Version = x
                    };
                }
            });

        var surfaceTypes = allowPbufferOnlyConfigs
            ? new[] { EGL_PBUFFER_BIT | EGL_WINDOW_BIT, EGL_WINDOW_BIT, EGL_PBUFFER_BIT }
            : new[] { EGL_PBUFFER_BIT | EGL_WINDOW_BIT, EGL_WINDOW_BIT };
        var formats = colorBufferFormats is { Count: > 0 } ? colorBufferFormats : EglColorBufferFormat.StandardOnly;
        var extensions = egl.QueryString(display, EGL_EXTENSIONS);
        var supportsFloatFormats = HasExtension(extensions, "EGL_EXT_pixel_format_float");

        var rejectedVersions = new List<string>();
        foreach (var cfg in cfgs)
        {
            if (!egl.BindApi(cfg.Api))
                continue;

            var error = EGL_SUCCESS;
            foreach (var format in formats)
            {
                if (format.FloatComponents && !supportsFloatFormats)
                    continue;
                if (useEglWindowSurfaceColorSpace && !SupportsWindowSurfaceColorSpace(format.ColorSpace, extensions))
                    continue;

                var found = FindConfig(cfg.RenderableTypeBit, format);
                if (found is not { } match)
                    continue;

                // EGL_RENDERABLE_TYPE doesn't tell which versions of the API are supported.
                // A standard format may still create the context when an extended one can't.
                if (!CanCreateContext(egl, display, match.Config, cfg.Attributes, out error))
                    continue;

                egl.GetConfigAttrib(display, match.Config, EGL_SAMPLES, out var sampleCount);
                egl.GetConfigAttrib(display, match.Config, EGL_STENCIL_SIZE, out var returnedStencilSize);
                return new EglConfigInfo(match.Config, cfg.Version, match.SurfaceType, cfg.Attributes, sampleCount,
                    returnedStencilSize, cfg.Api, format);
            }

            if (error != EGL_SUCCESS)
                rejectedVersions.Add($"{cfg.Version.Type} {cfg.Version.Major}.{cfg.Version.Minor} " +
                                     $"({(EglErrors)error})");
        }

        if (rejectedVersions.Count > 0)
            throw new OpenGlException("No suitable EGL config was found, eglCreateContext failed for: " +
                                      string.Join(", ", rejectedVersions));
        throw new OpenGlException("No suitable EGL config was found");

        (IntPtr Config, int SurfaceType)? FindConfig(int renderableTypeBit, EglColorBufferFormat format)
        {
            foreach (var surfaceType in surfaceTypes)
            foreach (var stencilSize in new[] { 8, 1, 0 })
            foreach (var depthSize in new[] { 8, 1, 0 })
            {
                var attribs = new List<int>
                {
                    EGL_SURFACE_TYPE, surfaceType,
                    EGL_RENDERABLE_TYPE, renderableTypeBit,
                    EGL_RED_SIZE, format.ColorBits,
                    EGL_GREEN_SIZE, format.ColorBits,
                    EGL_BLUE_SIZE, format.ColorBits,
                    EGL_ALPHA_SIZE, format.AlphaBits,
                    EGL_STENCIL_SIZE, stencilSize,
                    EGL_DEPTH_SIZE, depthSize
                };
                if (format.FloatComponents)
                {
                    attribs.Add(EGL_COLOR_COMPONENT_TYPE_EXT);
                    attribs.Add(EGL_COLOR_COMPONENT_TYPE_FLOAT_EXT);
                }

                attribs.Add(EGL_NONE);

                if (ChooseConfigWithProbe(egl, display, attribs.ToArray(), probeConfig) is { } config)
                    return (config, surfaceType);
            }

            return null;
        }
    }

    // Expects the API of the context to be already bound with eglBindAPI.
    private static bool CanCreateContext(EglInterface egl, IntPtr display, IntPtr config, int[] attributes,
        out int error)
    {
        var context = egl.CreateContext(display, config, IntPtr.Zero, attributes);
        if (context == IntPtr.Zero)
        {
            error = egl.GetError();
            return false;
        }

        egl.DestroyContext(display, context);
        error = EGL_SUCCESS;
        return true;
    }

    internal static PlatformSurfaceColorVolume CreateScRgbColorVolume(
        double? minimumNits,
        double? maximumNits,
        double? currentHeadroomRatio,
        PlatformTransferFunction transfer,
        double transferExponent = 0,
        double? maximumHeadroomRatio = null)
    {
        return new PlatformSurfaceColorVolume(
            new PlatformLuminanceRange(0, ScRgbReferenceWhiteNits),
            null,
            new PlatformLuminanceRange(minimumNits, maximumNits),
            transfer,
            transferExponent)
        {
            ReferenceWhiteScale = 1,
            HeadroomRatio = currentHeadroomRatio,
            MaximumHeadroomRatio = maximumHeadroomRatio,
            ToneMapping = PlatformToneMappingMode.Client,
            LuminanceBasis = PlatformLuminanceBasis.DisplayReported
        }.Normalize();
    }

    internal static int[] GetWindowSurfaceAttributes(PlatformColorSpace colorSpace) => colorSpace switch
    {
        PlatformColorSpace.ScRgbLinear =>
            new[] { EGL_GL_COLORSPACE, EGL_GL_COLORSPACE_SCRGB_LINEAR_EXT, EGL_NONE },
        _ => new[] { EGL_NONE }
    };

    internal static bool SupportsWindowSurfaceColorSpace(PlatformColorSpace colorSpace, string? extensions) =>
        colorSpace switch
        {
            PlatformColorSpace.Unmanaged => true,
            PlatformColorSpace.ScRgbLinear =>
                HasExtension(extensions, "EGL_KHR_gl_colorspace") &&
                HasExtension(extensions, "EGL_EXT_gl_colorspace_scrgb_linear"),
            _ => false
        };

    private static bool HasExtension(string? extensions, string extension) =>
        extensions?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(extension, StringComparer.Ordinal) == true;

    
}

internal class EglConfigInfo
{
    public IntPtr Config { get; }
    public GlVersion Version { get; }
    public int SurfaceType { get; }
    public int[] Attributes { get; }
    public int SampleCount { get; }
    public int StencilSize { get; }
    public int Api { get; }
    public EglColorBufferFormat ColorBufferFormat { get; }

    public EglConfigInfo(IntPtr config, GlVersion version, int surfaceType, int[] attributes, int sampleCount,
        int stencilSize, int api, EglColorBufferFormat colorBufferFormat)
    {
        Config = config;
        Version = version;
        SurfaceType = surfaceType;
        Attributes = attributes;
        SampleCount = sampleCount;
        StencilSize = stencilSize;
        Api = api;
        ColorBufferFormat = colorBufferFormat;
    }
}
