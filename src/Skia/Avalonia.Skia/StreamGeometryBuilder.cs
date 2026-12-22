using System;
using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Platform;
using SkiaSharp;

namespace Avalonia.Skia;

internal sealed class StreamGeometryBuilder : IStreamGeometryBuilder
{
    private readonly SKPath _strokePath;
    private SKPath? _fillPath;
    private bool _isFilled;
    private Point _startPoint;
    private bool _isFigureBroken;
    private bool _built;
    // The start point of the current figure while it has no segments.
    private SKPoint? _emptyFigure;
    private List<SKPoint>? _emptyFigures;

    public StreamGeometryBuilder(IGeometryImpl? source)
    {
        switch (source)
        {
            case null:
                _strokePath = CreateEmptyPath();
                _fillPath = _strokePath;
                break;
            case GeometryImpl geometry:
                _strokePath = geometry.StrokePath.Clone() ?? CreateEmptyPath();
                _fillPath = ReferenceEquals(geometry.StrokePath, geometry.FillPath) ? _strokePath : geometry.FillPath.Clone();
                if (geometry.EmptyFigures is { } emptyFigures)
                    _emptyFigures = new(emptyFigures);
                break;
            default:
                throw new ArgumentException("The geometry wasn't created by the Skia render interface.", nameof(source));
        }
    }

    private SKPath Stroke
        => _strokePath;

    /// <summary>
    /// The stroke path, to add a segment to the current figure.
    /// </summary>
    private SKPath StrokeSegment
    {
        get
        {
            _emptyFigure = null;
            return _strokePath;
        }
    }

    private SKPath Fill
        => _fillPath ??= new();

    private bool Duplicate
        => _isFilled && !ReferenceEquals(_fillPath, Stroke);

    private void MoveStrokeTo(Point point)
    {
        CompleteEmptyFigure();
        _emptyFigure = point.ToSKPoint();
        Stroke.MoveTo(point.ToSKPoint());
    }

    private void CompleteEmptyFigure()
    {
        if (_emptyFigure is { } start)
            (_emptyFigures ??= new()).Add(start);
        _emptyFigure = null;
    }

    private void EnsureSeparateFillPath()
    {
        if (ReferenceEquals(Stroke, _fillPath))
            _fillPath = Stroke.Clone();
    }

    private void BreakFigure()
    {
        if (!_isFigureBroken)
        {
            _isFigureBroken = true;
            EnsureSeparateFillPath();
        }
    }

    /// <summary>
    /// Create new empty <see cref="SKPath"/>.
    /// </summary>
    /// <returns>Empty <see cref="SKPath"/></returns>
    private static SKPath CreateEmptyPath()
    {
        return new SKPath
        {
            FillType = SKPathFillType.EvenOdd
        };
    }

    /// <inheritdoc />
    public IGeometryImpl ToGeometry()
    {
        if (_built)
            throw new InvalidOperationException("The geometry has already been built.");

        _built = true;
        CompleteEmptyFigure();
        return new SimpleGeometryImpl(_strokePath, _fillPath, _emptyFigures);
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <inheritdoc />
    public void BeginFigure(Point startPoint, bool isFilled = true)
    {
        if (!isFilled)
            EnsureSeparateFillPath();

        _isFilled = isFilled;
        _startPoint = startPoint;
        _isFigureBroken = false;
        MoveStrokeTo(startPoint);
        if (Duplicate)
            Fill.MoveTo((float)startPoint.X, (float)startPoint.Y);
    }

    /// <inheritdoc />
    public void EndFigure(bool isClosed)
    {
        if (isClosed)
        {
            if (_isFigureBroken)
            {
                StrokeSegment.LineTo(_startPoint.ToSKPoint());
                _isFigureBroken = false;
            }
            else
                Stroke.Close();
            if (Duplicate)
                Fill.Close();
        }
    }

    /// <inheritdoc />
    public void SetFillRule(FillRule fillRule)
    {
        Fill.FillType = fillRule == FillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
    }

    /// <inheritdoc />
    public void LineTo(Point point, bool isStroked = true)
    {
        if (isStroked)
        {
            StrokeSegment.LineTo((float)point.X, (float)point.Y);
        }
        else
        {
            BreakFigure();
            MoveStrokeTo(point);
        }

        if (Duplicate)
            Fill.LineTo((float)point.X, (float)point.Y);
    }

    /// <inheritdoc />
    public void ArcTo(Point point, Size size, double rotationAngle, bool isLargeArc, SweepDirection sweepDirection, bool isStroked = true)
    {
        var arc = isLargeArc ? SKPathArcSize.Large : SKPathArcSize.Small;
        var sweep = sweepDirection == SweepDirection.Clockwise
            ? SKPathDirection.Clockwise
            : SKPathDirection.CounterClockwise;

        if (isStroked)
        {
            StrokeSegment.ArcTo(
                (float)size.Width,
                (float)size.Height,
                (float)rotationAngle,
                arc,
                sweep,
                (float)point.X,
                (float)point.Y);
        }
        else
        {
            BreakFigure();
            MoveStrokeTo(point);
        }

        if (Duplicate)
        {
            Fill.ArcTo(
                (float)size.Width,
                (float)size.Height,
                (float)rotationAngle,
                arc,
                sweep,
                (float)point.X,
                (float)point.Y);
        }
    }

    /// <inheritdoc />
    public void CubicBezierTo(Point point1, Point point2, Point point3, bool isStroked = true)
    {
        if (isStroked)
        {
            StrokeSegment.CubicTo((float)point1.X, (float)point1.Y, (float)point2.X, (float)point2.Y, (float)point3.X, (float)point3.Y);
        }
        else
        {
            BreakFigure();
            MoveStrokeTo(point3);
        }

        if (Duplicate)
            Fill.CubicTo((float)point1.X, (float)point1.Y, (float)point2.X, (float)point2.Y, (float)point3.X, (float)point3.Y);
    }

    /// <inheritdoc />
    public void QuadraticBezierTo(Point point1, Point point2, bool isStroked = true)
    {
        if (isStroked)
        {
            StrokeSegment.QuadTo((float)point1.X, (float)point1.Y, (float)point2.X, (float)point2.Y);
        }
        else
        {
            BreakFigure();
            MoveStrokeTo(point2);
        }

        if (Duplicate)
            Fill.QuadTo((float)point1.X, (float)point1.Y, (float)point2.X, (float)point2.Y);
    }
}
