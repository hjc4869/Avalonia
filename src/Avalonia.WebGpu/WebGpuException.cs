using System;

namespace Avalonia.WebGpu;

public class WebGpuException : Exception
{
    public WebGpuException(string message) : base(message)
    {
    }

    public WebGpuException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
