using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Platform;
using SkiaSharp;

namespace Avalonia.Skia
{
    /// <summary>
    /// A Skia implementation of a <see cref="Avalonia.Media.GeometryGroup"/>.
    /// </summary>
    internal class GeometryGroupImpl : GeometryImpl
    {
        public GeometryGroupImpl(FillRule fillRule, IReadOnlyList<IGeometryImpl> children)
        {
            var fillType = fillRule == FillRule.NonZero ? SKPathFillType.Winding : SKPathFillType.EvenOdd;
            var count = children.Count;
            
            var stroke = new SKPath
            {
                FillType = fillType
            };
            
            List<SKPoint>? emptyFigures = null;
            bool requiresFillPass = false;
            for (var i = 0; i < count; ++i)
            {
                if (children[i] is GeometryImpl geo)
                {
                    if (geo.StrokePath != null)
                        stroke.AddPath(geo.StrokePath);
                    if (!ReferenceEquals(geo.StrokePath, geo.FillPath))
                        requiresFillPass = true;
                    if (geo.EmptyFigures is { } childEmptyFigures)
                        (emptyFigures ??= new()).AddRange(childEmptyFigures);
                }
            }
            
            StrokePath = CachePathBounds(stroke);
            
            if (requiresFillPass)
            {
                var fill = new SKPath
                {
                    FillType = fillType
                };

                for (var i = 0; i < count; ++i)
                {
                    if (children[i] is GeometryImpl { FillPath: { } fillPath })
                        fill.AddPath(fillPath);
                }

                FillPath = CachePathBounds(fill);
            }
            else
                FillPath = stroke;

            EmptyFigures = emptyFigures;
            Bounds = GetBounds(stroke, emptyFigures);
        }

        internal override IReadOnlyList<SKPoint>? EmptyFigures { get; }
        public override Rect Bounds { get; }
        public override SKPath StrokePath { get; }
        public override SKPath FillPath { get; }
    }
}
