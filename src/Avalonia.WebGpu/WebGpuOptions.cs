using Avalonia.WebGpu;

// ReSharper disable once CheckNamespace
namespace Avalonia
{
    /// <summary>
    /// Options for the native WebGPU rendering backend.
    /// </summary>
    public class WebGpuOptions
    {
        /// <summary>
        /// The kind of GPU to prefer on systems that have several.
        /// </summary>
        public WebGpuPowerPreference PowerPreference { get; set; }

        /// <summary>
        /// Validates every WebGPU call and logs the errors. This has a significant CPU cost.
        /// </summary>
        public bool EnableValidation { get; set; }
    }
}

namespace Avalonia.WebGpu
{
    /// <summary>
    /// The kind of GPU to prefer on systems that have several.
    /// </summary>
    public enum WebGpuPowerPreference
    {
        /// <summary>Leaves the choice to the WebGPU implementation.</summary>
        Default,

        /// <summary>Prefers power savings over performance.</summary>
        LowPower,

        /// <summary>Prefers performance over power savings.</summary>
        HighPerformance
    }
}
