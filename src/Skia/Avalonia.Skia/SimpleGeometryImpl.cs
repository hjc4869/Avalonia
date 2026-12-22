using System.Collections.Generic;
using SkiaSharp;

namespace Avalonia.Skia;

/// <summary>
/// A Skia geometry defined by stroke and fill paths.
/// </summary>
internal sealed class SimpleGeometryImpl(SKPath strokePath, SKPath? fillPath,
    IReadOnlyList<SKPoint>? emptyFigures = null)
    : GeometryImpl
{
    /// <inheritdoc />
    public override SKPath StrokePath { get; } = CachePathBounds(strokePath);

    /// <inheritdoc />
    public override SKPath? FillPath { get; } = CachePathBounds(fillPath);

    /// <inheritdoc />
    public override Rect Bounds { get; } = GetBounds(strokePath, emptyFigures);

    internal override IReadOnlyList<SKPoint>? EmptyFigures { get; } = emptyFigures;
}
