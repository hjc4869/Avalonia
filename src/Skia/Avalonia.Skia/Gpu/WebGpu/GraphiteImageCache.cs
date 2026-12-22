using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia.Logging;
using SkiaSharp;

namespace Avalonia.Skia.WebGpu;

/// <summary>
/// Textures of the raster images drawn with a Graphite recorder, which never uploads images by itself.
/// Textures drawn by the current frame are always kept; older ones are evicted by age and memory budget.
/// </summary>
internal sealed class GraphiteImageCache : IDisposable
{
    private static readonly TimeSpan s_maxIdleTime = TimeSpan.FromSeconds(10);

    private readonly long _budgetBytes;
    private readonly Dictionary<Key, LinkedListNode<Entry>> _entries = new();
    // Most recently used first.
    private readonly LinkedList<Entry> _usage = new();
    private long _totalBytes;
    private long _frame;

    public GraphiteImageCache(long budgetBytes) => _budgetBytes = budgetBytes;

    /// <summary>
    /// Returns the texture-backed version of the image, or null to skip the draw. The caller owns the
    /// returned reference.
    /// </summary>
    public SKImage FindOrCreate(SKGraphiteRecorder recorder, SKImage image, bool mipmapped)
    {
        try
        {
            var key = new Key(image.UniqueId, mipmapped);
            if (!_entries.TryGetValue(key, out var node)
                && (mipmapped || !_entries.TryGetValue(key with { Mipmapped = true }, out node)))
            {
                // Mipmaps add a third to the size of the base level.
                var bytes = image.Info.BytesSize64;
                node = _usage.AddFirst(new Entry(key, mipmapped ? bytes + bytes / 3 : bytes));
                _entries.Add(key, node);
                _totalBytes += node.Value.Bytes;
            }
            else
            {
                _usage.Remove(node);
                _usage.AddFirst(node);
            }

            var entry = node.Value;
            entry.LastFrame = _frame;
            entry.LastUsed = Stopwatch.GetTimestamp();
            return entry.Texture.FindOrCreate(recorder, image, entry.Key.Mipmapped);
        }
        catch (Exception e)
        {
            // Called from native code, which exceptions must not cross. Skia skips the draw.
            Logger.TryGet(LogEventLevel.Error, "Skia")?.Log(this, "Unable to upload an image: {0}", e);
            return null!;
        }
    }

    /// <summary>
    /// Evicts textures the finished frame didn't use.
    /// </summary>
    public void EndFrame()
    {
        while (_usage.Last is { } node && node.Value.LastFrame != _frame
               && (_totalBytes > _budgetBytes || Stopwatch.GetElapsedTime(node.Value.LastUsed) > s_maxIdleTime))
            Remove(node);
        _frame++;
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _usage.Remove(node);
        _entries.Remove(node.Value.Key);
        _totalBytes -= node.Value.Bytes;
        node.Value.Texture.Dispose();
    }

    public void Dispose()
    {
        while (_usage.Last is { } node)
            Remove(node);
    }

    private readonly record struct Key(uint ImageId, bool Mipmapped);

    private sealed class Entry(Key key, long bytes)
    {
        public Key Key { get; } = key;
        public long Bytes { get; } = bytes;
        public long LastFrame { get; set; }
        public long LastUsed { get; set; }

        // SkiaSharp's cache hands out references of the native image, which its public API can't do for
        // a plain SKImage. It is limited by image count, so each instance holds just one image.
        public SKGraphiteImageCache Texture { get; } = new();
    }
}
