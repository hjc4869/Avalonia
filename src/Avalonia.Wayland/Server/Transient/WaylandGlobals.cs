using System;
using System.Collections.Generic;
using Avalonia.Logging;
using Avalonia.OpenGL.Egl;
using Avalonia.Platform;
using Avalonia.Wayland.Screens;
using Avalonia.Wayland.Server.Interop;
using Avalonia.Wayland.Server.Transient.Rendering;
using NWayland;
using NWayland.Interop;
using NWayland.Protocols.ColorManagementV1;
using NWayland.Protocols.CursorShapeV1;
using NWayland.Protocols.FractionalScaleV1;
using NWayland.Protocols.LinuxDmabufV1;
using NWayland.Protocols.Plasma.Appmenu;
using NWayland.Protocols.Plasma.ServerDecorationPalette;
using NWayland.Protocols.PointerGesturesUnstableV1;
using NWayland.Protocols.TextInputUnstableV3;
using NWayland.Protocols.Viewporter;
using NWayland.Protocols.Wayland;
using NWayland.Protocols.XdgDecorationUnstableV1;
using NWayland.Protocols.XdgForeignUnstableV2;
using NWayland.Protocols.XdgOutputUnstableV1;
using NWayland.Protocols.XdgShell;
using NWayland.Protocols.XdgToplevelIconV1;

namespace Avalonia.Wayland.Server.Transient;

class WaylandGlobals
{
    public WlRegistry Registry { get; }
    private Dictionary<string, (uint name, uint version)> _knownGlobals = new();
    public WaylandOutputsTracker Outputs { get; }
    public event Action<uint>? GlobalRemoved;
    public WlShm WlShm { get; }
    public List<WlShm.FormatEnum> ShmFormats { get; } = new();
    public WlCompositor WlCompositor { get; }
    public XdgWmBase XdgWmBase { get; }
    public WlDataDeviceManager? DataDeviceManager { get; }
    public ZwpLinuxDmabufV1? LinuxDmabuf { get; }
    public WpFractionalScaleManagerV1? FractionalScaleManager { get; }
    public WpViewporter? Viewporter { get; }
    public ZwpTextInputManagerV3? TextInputManagerV3 { get; }
    public ZxdgExporterV2? XdgExporter { get; }
    /// <summary>
    /// Bound when the compositor advertises <c>zxdg_output_manager_v1</c>.
    /// When present, screens use <c>zxdg_output_v1.logical_*</c> as the
    /// authoritative logical bounds; otherwise we derive logical bounds
    /// as <c>wl_output.mode / wl_output.scale</c>.
    /// </summary>
    public ZxdgOutputManagerV1? XdgOutputManager { get; }
    /// <summary>
    /// Bound only when the compositor advertises
    /// <c>zxdg_decoration_manager_v1</c> AND the platform option
    /// <see cref="WaylandPlatformOptions.ForceDrawnDecorations"/> is
    /// false. <c>null</c> means we must use client-side decorations for
    /// every toplevel (no SSD negotiation will be attempted).
    /// </summary>
    public ZxdgDecorationManagerV1? XdgDecorationManager { get; }
    public string? AppId { get; }
    public bool UsePartialPresentation { get; }

    /// <summary>
    /// Bound when the compositor advertises <c>org_kde_kwin_appmenu_manager</c> (KWin). This is the
    /// only way to associate a toplevel with an exported dbusmenu on Wayland: KDE's
    /// com.canonical.AppMenu.Registrar translates registrations into X11 window properties and is
    /// therefore a no-op outside of X11.
    /// </summary>
    public OrgKdeKwinAppmenuManager? AppmenuManager { get; }

    /// <summary>
    /// Bound when the compositor advertises <c>org_kde_kwin_server_decoration_palette_manager</c>
    /// (KWin). Picks the KDE colour scheme a server-side decoration is painted with, which is the
    /// only way to get a dark title bar on a light Plasma desktop (or the other way round).
    /// </summary>
    public OrgKdeKwinServerDecorationPaletteManager? DecorationPaletteManager { get; }

    /// <summary>
    /// Bound when the compositor advertises <c>xdg_toplevel_icon_manager_v1</c>. <c>null</c> means
    /// per-window icons can't be published and the compositor falls back to the icon from the
    /// application's desktop-entry file.
    /// </summary>
    public XdgToplevelIconManagerV1? ToplevelIconManager { get; }

    /// <summary>
    /// Bound when the compositor advertises <c>wp_color_manager_v1</c> and the app prefers an advanced
    /// color presentation via <see cref="WaylandPlatformOptions.ColorPresentationPreferences"/>.
    /// <c>null</c> means surfaces are left untagged and therefore treated as plain sRGB by the compositor.
    /// </summary>
    public WaylandColorManager? ColorManager { get; }

    /// <summary>
    /// Bound when the compositor advertises <c>wp_cursor_shape_manager_v1</c>. When present, standard
    /// cursors are named rather than drawn by us, so the compositor picks the image from the user's
    /// theme at the right size and scale. <c>null</c> means every cursor goes through the
    /// locally themed surfaces of <see cref="CursorManager"/>.
    /// </summary>
    public WpCursorShapeManagerV1? CursorShapeManager { get; }

    public bool HasFractionalScaling => FractionalScaleManager != null && Viewporter != null;

    class RegistryListener(WaylandGlobals p) : NWayland.Protocols.Wayland.WlRegistry.Listener
    {
        protected override void Global(WlRegistry eventSender, uint name, string @interface, uint version)
        {
            p._knownGlobals[@interface] = (name, version);
            if (@interface == WlOutput.ProxyType.Interface.Name)
            {
                p.Outputs.AddGlobal(p, name, version);
            }
            else if (@interface == WlSeat.ProxyType.Interface.Name)
            {
                p.OnSeatGlobal(name, version);
            }
            else if (@interface == ZwpPointerGesturesV1.ProxyType.Interface.Name)
            {
                p.InputDispatcher.OnPointerGesturesAdded(eventSender, name, version);
            }
        }

        protected override void GlobalRemove(WlRegistry eventSender, uint name)
        {
            p.InputDispatcher.OnSeatRemoved(name);
            p.InputDispatcher.OnPointerGesturesRemoved(name);
            p.GlobalRemoved?.Invoke(name);
        }
    }

    private const uint SeatMinVersion = 5;

    private void OnSeatGlobal(uint globalName, uint version)
    {
        var bindVersion = Math.Min(version, 9);
        if (bindVersion < SeatMinVersion)
            return;
        InputDispatcher.OnSeatAdded(globalName, Registry, bindVersion);
    }

    T? Bind<T>(uint minVersion, uint maxVersion, IWlEventsListener? listener) where T : WlProxy, IWlProxyTypeDescriptorProvider
    {
        var descriptor = T.ProxyType;
        if (descriptor.Interface.Version < maxVersion)
            throw new AvaloniaWaylandException(
                $"{descriptor.Interface.Name} v{maxVersion} is not supported by current bindings");
        
        if (!_knownGlobals.TryGetValue(descriptor.Interface.Name, out var global))
            return null;
        if (global.version < minVersion)
            return null;
        return Registry.Bind<T>(global.name, Math.Min(global.version, maxVersion), listener);
    }

    T BindRequired<T>(uint minVersion, uint maxVersion,
        IWlEventsListener? listener) where T : WlProxy, IWlProxyTypeDescriptorProvider
    {
        var rv = Bind<T>(minVersion, maxVersion, listener);
        if (rv == null)
            throw new AvaloniaWaylandException(
                $"Required wayland global {T.ProxyType.Interface.Name} (>={minVersion}) not found");
        return rv;
    }

    class ShmListener(WaylandGlobals globals) : WlShm.Listener
    {
        protected override void Format(WlShm eventSender, WlShm.FormatEnum format)
        {
            globals.ShmFormats.Add(format);
            base.Format(eventSender, format);
        }
    }

    class XdgWmBaseListener : XdgWmBase.Listener
    {
        protected override void Ping(XdgWmBase eventSender, uint serial)
        {
            eventSender.Pong(serial);
        }
    }
    
    public WaylandGlobals(WaylandConnection connection, WaylandWorker worker, WaylandPlatformOptions platformOptions,
        WaylandOutputsSinkProxy? outputsSink)
    {
        Connection = connection;
        Worker = worker;
        AppId = platformOptions.AppId;
        UsePartialPresentation = platformOptions.UsePartialPresentation ?? false;
        InputDispatcher = new WaylandInputDispatcher(this);
        Outputs = new WaylandOutputsTracker(outputsSink);
        Registry = connection.Display.GetRegistry(new RegistryListener(this), connection.Queue);
        // Use a roundtrip to ensure we get all existing globals before our own event loop runs
        connection.Queue.Roundtrip();
        WlShm = BindRequired<WlShm>(1, 1, new ShmListener(this));
        WlCompositor = BindRequired<WlCompositor>(4, 6, null);
        XdgWmBase = BindRequired<XdgWmBase>(3, 4, new XdgWmBaseListener());
        CursorManager = new WaylandCursorManager(connection.Display, WlShm, WlCompositor);
        CursorShapeManager = Bind<WpCursorShapeManagerV1>(1, 2, null);
        DataDeviceManager = Bind<WlDataDeviceManager>(3, 3, null);
        LinuxDmabuf = Bind<ZwpLinuxDmabufV1>(4, 4, null);
        FractionalScaleManager = Bind<WpFractionalScaleManagerV1>(1, 1, null);
        Viewporter = Bind<WpViewporter>(1, 1, null);
        TextInputManagerV3 = Bind<ZwpTextInputManagerV3>(1, 1, null);
        XdgExporter = Bind<ZxdgExporterV2>(1, 1, null);
        // Require v3 of zxdg_output_manager_v1 so wl_output.done acts as
        // the unified terminator (xdg_output.done is deprecated since
        // v3). Simplifies init-batch gating — same pragmatism as the
        // wl_output v2 minimum.
        XdgOutputManager = Bind<ZxdgOutputManagerV1>(3, 3, null);
        if (XdgOutputManager != null)
            Outputs.AttachXdgOutputManager(XdgOutputManager);
        // ForceDrawnDecorations is a test/debug option: skip binding the
        // SSD manager so toplevels behave as if the compositor never
        // advertised support, exercising the CSD code path.
        XdgDecorationManager = platformOptions.ForceDrawnDecorationsInternal
            ? null
            : Bind<ZxdgDecorationManagerV1>(1, 1, null);
        AppmenuManager = Bind<OrgKdeKwinAppmenuManager>(1, 2, null);
        DecorationPaletteManager = Bind<OrgKdeKwinServerDecorationPaletteManager>(1, 1, null);
        ToplevelIconManager = Bind<XdgToplevelIconManagerV1>(1, 1, null);
        
        // Seats may have been announced before the data-device manager / text-input
        // manager were bound — InputDispatcher backfills now and constructs the
        // text-input-v3 facade if the manager is available.
        // Seats are bound reactively via RegistryListener and managed by InputDispatcher
        InputDispatcher.OnInitialGlobalsBound();

        // Collect events from bound globals
        connection.Queue.Roundtrip();

        var preferences = platformOptions.ColorPresentationPreferences ?? [];
        var advancedColor = preferences.Count > 0 && preferences[0] != WaylandColorPresentationMode.Sdr;
        if (advancedColor && _knownGlobals.TryGetValue(WpColorManagerV1.ProxyType.Interface.Name, out var colorManagerGlobal))
        {
            ColorManager = WaylandColorManager.TryCreate(connection, Registry, colorManagerGlobal.name,
                colorManagerGlobal.version);
        }

        WaylandPlatformGraphics.IWaylandGraphics? gpu = null;
        foreach (var renderingMode in platformOptions.RenderingMode)
        {
            if (renderingMode == WaylandRenderingMode.Software)
                break;

            gpu = renderingMode switch
            {
                WaylandRenderingMode.Egl => TryCreateEglGraphics(platformOptions, preferences, advancedColor),
                WaylandRenderingMode.WebGpu => TryCreateGraphics(preferences, advancedColor,
                    colorSpace => WaylandWebGpuPlatformGraphics.TryCreate(connection, WlCompositor, colorSpace)),
                _ => null
            };
            if (gpu is not null)
                break;
        }

        worker.PlatformGraphics.Initialize(gpu);

        // TODO: sanity checks
    }

    private WaylandPlatformGraphics.IWaylandGraphics? TryCreateEglGraphics(WaylandPlatformOptions platformOptions,
        IReadOnlyList<WaylandColorPresentationMode> preferences, bool advancedColor)
    {
        // GPU swapchain selection. Default is WSI (wl_egl_window +
        // eglSwapBuffers) — required for NVIDIA and most resilient to driver
        // quirks. Opt in to the dmabuf path (we own the allocator) by setting
        // UseDmabufSwapchain = true.
        if (platformOptions.UseDmabufSwapchain == true && LinuxDmabuf != null)
            return WaylandEglDmaBufPlatformGraphics.TryCreate(Connection, this, platformOptions.GlProfiles);

        return TryCreateGraphics(preferences, advancedColor, colorSpace =>
            WaylandEglWsiPlatformGraphics.TryCreate(Connection, platformOptions.GlProfiles,
                colorSpace == PlatformColorSpace.Unmanaged
                    ? EglColorBufferFormat.StandardOnly
                    : BuildColorBufferFormats(colorSpace)));
    }

    /// <summary>
    /// Creates graphics for the first color presentation that both the compositor and the graphics API support,
    /// falling back to standard output.
    /// </summary>
    private WaylandPlatformGraphics.IWaylandGraphics? TryCreateGraphics(
        IReadOnlyList<WaylandColorPresentationMode> preferences, bool advancedColor,
        Func<PlatformColorSpace, WaylandPlatformGraphics.IWaylandGraphics?> tryCreate)
    {
        if (ColorManager is { } manager)
        {
            foreach (var candidate in preferences)
            {
                if (candidate == WaylandColorPresentationMode.Sdr)
                    break;
                if (!manager.TrySelectPresentation(candidate, out var desired))
                {
                    Logger.TryGet(LogEventLevel.Information, "Wayland")?.Log(this,
                        "Color presentation {0} is not supported by the compositor", candidate);
                    continue;
                }
                var graphics = tryCreate(desired);
                if (graphics?.ColorFormat.ColorSpace == desired && manager.TryCreateImageDescription(desired))
                {
                    Logger.TryGet(LogEventLevel.Information, "Wayland")?.Log(this,
                        "Selected color presentation {0}, native format {1}", candidate, graphics.ColorFormat);
                    return graphics;
                }
                graphics?.Dispose();
                manager.DestroyImageDescription();
                Logger.TryGet(LogEventLevel.Information, "Wayland")?.Log(this,
                    "Color presentation {0} failed format or image-description negotiation", candidate);
            }
        }

        ColorManager?.DestroyImageDescription();
        var standard = tryCreate(PlatformColorSpace.Unmanaged);
        if (advancedColor && standard is not null)
            Logger.TryGet(LogEventLevel.Information, "Wayland")?.Log(this, "Selected SDR presentation fallback");
        return standard;
    }

    // FP16 comes first for every advanced color surface: 10-bit configs carry only two alpha bits,
    // which erase drawn shadows and antialiased edges. The trailing standard config makes an
    // unavailable format fail the color space check rather than EGL display creation.
    private static IReadOnlyList<EglColorBufferFormat> BuildColorBufferFormats(PlatformColorSpace colorSpace) =>
        colorSpace switch
        {
            // 10-bit is PQ's native HDR precision, so it remains the fallback when FP16 is unavailable.
            PlatformColorSpace.Rec2020Pq =>
            [
                EglColorBufferFormat.Float16(colorSpace),
                EglColorBufferFormat.Rgb10A2(colorSpace),
                EglColorBufferFormat.Standard
            ],
            // scRGB needs a float encoding. Wide gamut is FP16-only because 8-bit wide gamut bands sRGB content.
            _ =>
            [
                EglColorBufferFormat.Float16(colorSpace),
                EglColorBufferFormat.Standard
            ]
        };

    public WaylandConnection Connection { get; }
    public WaylandWorker Worker { get; }
    public WaylandInputDispatcher InputDispatcher { get; }
    public WaylandCursorManager CursorManager { get; }

    public void Dispose()
    {
        InputDispatcher.Dispose();
        ColorManager?.Dispose();
        Worker.PlatformGraphics.Reset();
    }
}
