# WebGPU rendering

Avalonia can render through the WebGPU API of the browser. The backend is opt-in:

```csharp
new BrowserPlatformOptions
{
    RenderingMode = [BrowserRenderingMode.WebGpu, BrowserRenderingMode.WebGL2, BrowserRenderingMode.Software2D]
}
```

The next mode of the list is used when WebGPU is unavailable. It needs a secure context (HTTPS or localhost), and
`PreferHdr` additionally needs a browser that accepts the `srgb-linear` canvas color space.

No extra native library is involved: SkiaSharp's WebAssembly archive contains Skia Graphite and the emdawnwebgpu bindings.

## Design

| Part | Role |
| --- | --- |
| `src/Avalonia.WebGpu` | Contracts for devices, surfaces and frames |
| `src/Skia/Avalonia.Skia/Gpu/WebGpu` | Drawing with Skia Graphite |
| `BrowserWebGpuRenderTarget`, `webGpuRenderTarget.ts` | Canvas surfaces |

`IWebGpuPlatformGraphicsContext` exposes the instance, device and queue as handles of the WebGPU C API, which is what
Graphite consumes. JavaScript owns the device and canvas, and emdawnwebgpu maps its objects to handles.

A frame acquires the texture of the canvas, wraps it in an `SKSurface`, and draws. Ending it snaps the recorder, inserts
the recording and submits it. The browser presents the texture once the current task ends.

### Differences from Ganesh

Graphite is a different Skia backend from the one used with WebGL and the native graphics APIs:

- `ISkiaSharpApiLease.GrContext` is null. Use `GraphiteRecorder` to create surfaces and textures, and never snap it.
- Raster images aren't uploaded implicitly. `GraphiteImageCache` does that within a memory budget.
- `SKSurface.ReadPixels` fails on Graphite surfaces. `ISkiaSharpApiLease.RequestReadPixels` works with every renderer.
  With WebGPU it completes after the lease ended, since browsers can't wait for the GPU.
- A custom shader that Skia translates into invalid WGSL costs the whole frame, not just its own draw. Shaders from
  outside the application should be tried on an offscreen surface first.
- Curved shapes are always antialiased. `EdgeMode.Aliased` only affects pixel-aligned rectangles.
- Paths use cached, analytically antialiased masks. `SkiaOptions.UseStencilBuffers` switches to multisampling.
- Text is antialiased in grayscale. Subpixel antialiasing needs dual source blending, which the browser build of Skia
  gets wrong.

### Lost devices

A context reports itself as lost when its device is, and the compositor then creates a new one along with new render
targets. The page requests a replacement device until one is available, and then every view draws again. The Graphite
context of a lost device is kept alive, since Skia terminates the application when a context with unfinished work is
destroyed.

With `WasmEnableThreads`, the canvas belongs to a worker. Chromium doesn't show anything drawn to such a WebGPU canvas
after its GPU process restarted, so the page stays blank until it is reloaded.

## Testing

The browser sample takes the mode as a query parameter: `?RenderingMode=WebGpu`. To test the loss of a device, send the
DevTools command `Browser.crashGpuProcess`.

## Not implemented

- `ICompositionGpuInterop` and OpenGL controls, which need textures shared with other graphics APIs.
