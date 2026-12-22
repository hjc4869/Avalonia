import { WebRenderTarget } from "./webRenderTarget";

// The WebGPU types are missing from the TypeScript version in use, so only what is needed is declared.
interface GpuDevice {
    lost: Promise<{ reason: string; message: string }>;
    addEventListener: (type: "uncapturederror", listener: (event: { error: { message: string } }) => void) => void;
}

interface GpuAdapter {
    features: Set<string>;
    limits: { [name: string]: unknown };
    requestDevice: (descriptor: { requiredFeatures: string[]; requiredLimits: { [name: string]: number } }) => Promise<GpuDevice>;
}

interface Gpu {
    requestAdapter: (options?: { powerPreference?: string }) => Promise<GpuAdapter | null>;
    getPreferredCanvasFormat: () => string;
}

interface GpuCanvasConfiguration {
    device: GpuDevice;
    format: string;
    usage: number;
    alphaMode: string;
    colorSpace: string;
    toneMapping: { mode: string };
}

interface GpuCanvasContext {
    configure: (configuration: GpuCanvasConfiguration) => void;
    getConfiguration?: () => GpuCanvasConfiguration | null;
    getCurrentTexture: () => object;
}

// The emdawnwebgpu runtime Skia is linked to. It maps JavaScript objects to the handles of webgpu.h.
interface EmscriptenWebGpu {
    importJsDevice: (device: GpuDevice) => number;
    importJsTexture: (texture: object, parentPtr: number) => number;
}

function getWebGpu(): EmscriptenWebGpu | undefined {
    const self = globalThis as any;
    const module = self.Module ?? self.getDotnetRuntime(0)?.Module;
    return module?.WebGPU;
}

// Features Skia Graphite looks for, except dual-source-blending. When that is enabled, the browser build of
// Skia selects shaders with two outputs but blends them as if the second one was zero, which erases the
// background of subpixel antialiased text.
const optionalFeatures = [
    "shader-f16",
    "float32-filterable",
    "texture-formats-tier1",
    "texture-compression-bc",
    "texture-compression-etc2",
    "subgroups"
];

// GPUTextureUsage.COPY_SRC | COPY_DST | TEXTURE_BINDING | RENDER_ATTACHMENT
const canvasTextureUsage = 0x01 | 0x02 | 0x04 | 0x10;

export class WebGpuRenderTarget extends WebRenderTarget {
    // Shared by the render targets of a thread. The handle changes when a lost device is replaced.
    private static device?: GpuDevice;
    private static deviceHandle = 0;
    private static readonly deviceReplacedHandlers: Array<() => void> = [];

    public readonly isHdr: boolean;
    public readonly isBgra: boolean;
    private readonly context: GpuCanvasContext;
    private readonly format: string;
    private configuredDevice?: GpuDevice;

    constructor(canvas: HTMLCanvasElement | OffscreenCanvas, preferHdr: boolean) {
        const gpu = WebGpuRenderTarget.gpu;
        const device = WebGpuRenderTarget.device;
        if (!gpu || !device) {
            throw new Error("No WebGPU device is available.");
        }

        // A canvas can't change its context type, so this comes after everything that may fail.
        const context = canvas.getContext("webgpu" as any) as unknown as GpuCanvasContext | null;
        if (!context) {
            throw new Error("HTMLCanvasElement.getContext(webgpu) returned null.");
        }

        super(canvas, "webgpu");
        this.context = context;
        this.isHdr = preferHdr && this.tryConfigureHdr(device);
        this.format = this.isHdr ? "rgba16float" : gpu.getPreferredCanvasFormat();
        this.isBgra = this.format === "bgra8unorm";
        this.configure(device);
    }

    private static get gpu(): Gpu | undefined {
        return (globalThis.navigator as any).gpu;
    }

    /**
     * Requests a device for the calling thread. Render targets are created synchronously, so this has to
     * complete before the first one.
     */
    public static async initialize(): Promise<boolean> {
        if (WebGpuRenderTarget.device) {
            return true;
        }

        try {
            const webGpu = getWebGpu();
            if (!webGpu) {
                throw new Error("Skia was linked without WebGPU support.");
            }
            const adapter = await WebGpuRenderTarget.gpu?.requestAdapter();
            if (!adapter) {
                throw new Error("The browser has no WebGPU adapter.");
            }

            const requiredLimits: { [name: string]: number } = {};
            for (const name in adapter.limits) {
                const value = adapter.limits[name];
                if (typeof value === "number") {
                    requiredLimits[name] = value;
                }
            }
            const device = await adapter.requestDevice({
                requiredFeatures: optionalFeatures.filter(feature => adapter.features.has(feature)),
                requiredLimits
            });
            device.addEventListener("uncapturederror", event => {
                console.error("Avalonia: WebGPU error:", event.error.message);
            });

            WebGpuRenderTarget.device = device;
            WebGpuRenderTarget.deviceHandle = webGpu.importJsDevice(device);
            // eslint-disable-next-line @typescript-eslint/no-floating-promises
            device.lost.then(async info => {
                console.error(`Avalonia: WebGPU device lost (${info.reason}): ${info.message}`);
                await WebGpuRenderTarget.replaceDevice();
            });
            return true;
        } catch (error) {
            console.warn("Avalonia: WebGPU is unavailable.", error);
            return false;
        }
    }

    private static async replaceDevice(): Promise<void> {
        WebGpuRenderTarget.device = undefined;
        WebGpuRenderTarget.deviceHandle = 0;

        // Adapters are unavailable for a moment when the GPU process of the browser restarts.
        for (let delay = 250; !await WebGpuRenderTarget.initialize(); delay = Math.min(delay * 2, 8000)) {
            await new Promise(resolve => setTimeout(resolve, delay));
        }

        for (const handler of WebGpuRenderTarget.deviceReplacedHandlers) {
            handler();
        }
    }

    /** Losing the device clears every canvas, so their owners have to draw again once it is replaced. */
    public static addDeviceReplacedHandler(handler: () => void): void {
        WebGpuRenderTarget.deviceReplacedHandlers.push(handler);
    }

    /** The WGPUDevice handle, or 0 while there is no device. */
    public static getDeviceHandle(): number {
        return WebGpuRenderTarget.deviceHandle;
    }

    private tryConfigureHdr(device: GpuDevice): boolean {
        try {
            this.context.configure(this.createConfiguration(device, "rgba16float", "srgb-linear", "extended"));
            const actual = this.context.getConfiguration?.();
            // Browsers ignore dictionary members they don't know.
            if (actual?.toneMapping?.mode === "extended" && actual.colorSpace === "srgb-linear") {
                return true;
            }
            console.warn("Avalonia: extended range WebGPU output is not supported; using SDR.");
        } catch (error) {
            console.warn("Avalonia: HDR initialization failed; using SDR.", error);
        }
        return false;
    }

    private createConfiguration(device: GpuDevice, format: string, colorSpace: string, toneMapping: string): GpuCanvasConfiguration {
        return {
            device,
            format,
            usage: canvasTextureUsage,
            alphaMode: "premultiplied",
            colorSpace,
            toneMapping: { mode: toneMapping }
        };
    }

    private configure(device: GpuDevice): void {
        this.context.configure(this.isHdr
            ? this.createConfiguration(device, this.format, "srgb-linear", "extended")
            : this.createConfiguration(device, this.format, "srgb", "standard"));
        this.configuredDevice = device;
    }

    /**
     * Returns the WGPUTexture handle of the next frame, which the caller has to release. The browser
     * presents the texture once the current task ends.
     */
    public static beginFrame(target: WebGpuRenderTarget, width: number, height: number): number {
        const device = WebGpuRenderTarget.device;
        const webGpu = getWebGpu();
        if (!device || !webGpu) {
            return 0;
        }
        if (target.configuredDevice !== device) {
            target.configure(device);
        }

        // Assigning the size replaces the texture even when the value stays the same.
        if (target.canvas.width !== width) { target.canvas.width = width; }
        if (target.canvas.height !== height) { target.canvas.height = height; }
        return webGpu.importJsTexture(target.context.getCurrentTexture(), WebGpuRenderTarget.deviceHandle);
    }
}
