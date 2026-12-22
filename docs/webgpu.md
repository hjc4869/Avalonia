# WebGPU rendering

Avalonia can render through WebGPU: with [Dawn](https://dawn.googlesource.com/dawn) on native platforms and with
the browser's own implementation on the web. The backend is opt-in. Native support covers Linux (X11 and Wayland).

## Enabling it

Every rendering mode list falls back to its next entry when WebGPU is unavailable.

| Platform | Option |
| --- | --- |
| Wayland | `WaylandPlatformOptions.RenderingMode` with `WaylandRenderingMode.WebGpu` |
| X11 | `X11PlatformOptions.RenderingMode` with `X11RenderingMode.WebGpu` |
| Browser | `BrowserPlatformOptions.RenderingMode` with `BrowserRenderingMode.WebGpu` |

`WebGpuOptions` selects the GPU preference and turns on Dawn's validation, whose errors go to the `WebGPU` log area.
Validation is off by default because Graphite's commands are trusted and checking them is expensive.

The browser needs a secure context (HTTPS or localhost). `PreferHdr` additionally needs a browser that accepts the
`srgb-linear` canvas color space.

### Native libraries

The Linux build of SkiaSharp has no Dawn support, so an application has to supply two libraries that match each other:

- `libwebgpu_dawn.so`, built with X11 and Wayland surfaces.
- `libSkiaSharp.so`, built with `skia_use_dawn` against the headers of that Dawn revision and linked to it.

Both must be in the same directory, so that Avalonia and Skia share one Dawn instance. The `LightStudio.WebGPU` (159.0.1
or later) and `LightStudio.SkiaSharp.WebGPU` packages provide them. Without them, `SKGraphiteContext.IsBackendAvailable`
reports Dawn as missing and the next rendering mode is used.

Wide color and HDR output on Wayland also need Dawn to create its swapchain with `VK_COLOR_SPACE_PASS_THROUGH_EXT`.
Avalonia owns the color management object of a `wl_surface`, and Mesa claims it for every other color space, which the
compositor answers with a fatal protocol error.

The browser needs nothing extra: SkiaSharp's WebAssembly archive contains Graphite and the emdawnwebgpu bindings.

## Design

| Part | Role |
| --- | --- |
| `src/Avalonia.WebGpu` | Contracts for devices, surfaces and frames, and their implementation on Dawn |
| `src/Skia/Avalonia.Skia/Gpu/WebGpu` | Drawing with Skia Graphite |
| `src/Avalonia.X11/WebGpu`, `WaylandWebGpuPlatformGraphics` | Native window surfaces |
| `BrowserWebGpuRenderTarget`, `webGpuRenderTarget.ts` | Canvas surfaces |

`IWebGpuPlatformGraphicsContext` exposes the instance, device and queue as handles of the WebGPU C API, which is what
Graphite consumes. Natively they come from Dawn. In the browser, JavaScript owns the device and canvas, and
emdawnwebgpu maps its objects to handles.

The C API is bound by hand in `Interop`, limited to creating devices and presenting. Struct layouts follow the
`webgpu.h` of the Dawn revision in use and have to be checked when that changes.

### Frames

A frame acquires the surface texture, wraps it in an `SKSurface`, and draws. Ending it snaps the recorder, inserts the
recording, submits it and presents. One recorder serves all windows of a compositor.

Presenting must not block, because the compositor paces frames: the swapchain prefers mailbox and immediate modes. On
Wayland, presenting commits the `wl_surface`, so frame callbacks and other per-frame state are staged just before it.

### Differences from Ganesh

Graphite is a different Skia backend from the one used with OpenGL, Vulkan and Metal:

- `ISkiaSharpApiLease.GrContext` is null. Use `GraphiteRecorder` to create surfaces and textures, and never snap it.
- Raster images aren't uploaded implicitly. `GraphiteImageCache` does that within a memory budget.
- `SKSurface.ReadPixels` fails on Graphite surfaces. `ISkiaSharpApiLease.RequestReadPixels` works with every renderer.
  It completes before returning, except in the browser, which can't wait for the GPU.
- A custom shader that Skia translates into invalid WGSL costs the browser the whole frame, not just its own draw.
  Shaders from outside the application should be tried on an offscreen surface first.
- Curved shapes are always antialiased. `EdgeMode.Aliased` only affects pixel-aligned rectangles.
- Paths use cached, analytically antialiased masks. `SkiaOptions.UseStencilBuffers` switches to multisampling.
- Subpixel text antialiasing needs dual source blending. The browser build of Skia blends that incorrectly, so text is
  antialiased in grayscale there.

### Lost devices

A context reports itself as lost when its device is, and the compositor then creates a new one along with new render
targets. The browser requests a replacement device until one is available. The Graphite context of a lost browser device
is kept alive, since Skia terminates the application when a context with unfinished work is destroyed there.

With `WasmEnableThreads`, the canvas belongs to a worker. Chromium doesn't show anything drawn to such a WebGPU canvas
after its GPU process restarted, so the page stays blank until it is reloaded.

### Choosing an adapter on X11

Dawn doesn't consider whether an adapter can present to a window. Mesa breaks the X connection when it can't, for
example without DRI3, and Xlib then exits the process. A few frames are therefore presented on a separate connection
before WebGPU is selected.

## Testing

Set `WebGpuNativeDirectory` to the directory with both native libraries. The build then copies them to the output:

```bash
dotnet run --project samples/ControlCatalog.Desktop -p:WebGpuNativeDirectory=<directory> -- --webgpu --webgpu-validation
```

The browser sample takes the mode as a query parameter: `?RenderingMode=WebGpu`. To test the loss of a device, send the
DevTools command `Browser.crashGpuProcess`.

The render tests compare WebGPU output with the reference images when it is enabled:

```bash
dotnet build tests/Avalonia.Skia.RenderTests -p:WebGpuNativeDirectory=<directory>
AVALONIA_RENDER_TESTS_ENABLE_WEBGPU=1 dotnet test --project tests/Avalonia.Skia.RenderTests --no-build
```

## Not implemented

- Native support on Windows, macOS, Android and iOS. The swapchain, device and Skia parts are shared; those platforms
  need a surface factory and native libraries.
- `ICompositionGpuInterop` and OpenGL controls, which need textures shared with other graphics APIs.
- Partial presentation.
