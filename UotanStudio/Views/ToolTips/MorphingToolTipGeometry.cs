// Ported from ShadUI (https://github.com/Sylinko/shad-ui), commit 25e463bfe921ac9c41e2f99c60bd6d50e79ff267.
// Copyright (c) 2025 Accountech Business Management Services. MIT License.

using Avalonia;
using Avalonia.Controls;

namespace UotanStudio.Views.ToolTips;

internal enum MorphingToolTipEdge
{
    Top,
    Bottom,
    Left,
    Right,
    None,
}

internal readonly record struct MorphingToolTipPlacementResult(
    Point VisualTopLeft,
    MorphingToolTipEdge Edge);

/// <summary>
/// Pure placement, flip/clamp, and glide geometry helpers for <see cref="MorphingToolTipService"/>.
/// </summary>
internal static class MorphingToolTipGeometry
{
    public const double DefaultGap = 6.0;
    public const double WorkAreaPadding = 6.0;
    public const double CompactControlMaxWidth = 280.0;
    public const double CompactControlMaxHeight = 80.0;
    public const double WideRowMaxHeight = 44.0;
    public const double MaxGlideDistance = 260.0;
    public const double MinGlideDurationMs = 135.0;
    public const double MaxGlideDurationMs = 175.0;
    public const double PointerOffsetX = 14.0;
    public const double PointerOffsetY = 18.0;

    public static MorphingToolTipPlacementResult ComputeTargetPlacement(
        Rect anchorRect,
        Point pointerPos,
        Size cardSize,
        PlacementMode? explicitPlacement,
        double horizontalOffset,
        double verticalOffset,
        Rect workArea)
    {
        var w = cardSize.Width;
        var h = cardSize.Height;

        double x;
        double y;
        MorphingToolTipEdge edge;

        if (explicitPlacement is null)
        {
            switch (anchorRect)
            {
                case { Width: <= CompactControlMaxWidth, Height: <= CompactControlMaxHeight }:
                    x = anchorRect.Center.X - w / 2.0 + horizontalOffset;
                    (y, edge) = PlaceAboveWithBottomFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
                case { Width: > CompactControlMaxWidth, Height: <= WideRowMaxHeight }:
                    x = pointerPos.X - w / 2.0 + horizontalOffset;
                    (y, edge) = PlaceAboveWithBottomFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
                default:
                    (x, y, edge) = PlaceAbovePointer(pointerPos, w, h, PointerOffsetX + horizontalOffset, DefaultGap + 6.0 - verticalOffset, workArea);
                    break;
            }
        }
        else
        {
            switch (explicitPlacement.Value)
            {
                case PlacementMode.Top:
                    x = anchorRect.Center.X - w / 2.0 + horizontalOffset;
                    (y, edge) = PlaceAboveWithBottomFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
                case PlacementMode.Bottom:
                    x = anchorRect.Center.X - w / 2.0 + horizontalOffset;
                    (y, edge) = PlaceBelowWithTopFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
                case PlacementMode.Left:
                    (x, edge) = PlaceLeftWithRightFlip(anchorRect, w, DefaultGap, horizontalOffset, workArea);
                    y = anchorRect.Center.Y - h / 2.0 + verticalOffset;
                    break;
                case PlacementMode.Right:
                    (x, edge) = PlaceRightWithLeftFlip(anchorRect, w, DefaultGap, horizontalOffset, workArea);
                    y = anchorRect.Center.Y - h / 2.0 + verticalOffset;
                    break;
                case PlacementMode.Center:
                    x = anchorRect.Center.X - w / 2.0 + horizontalOffset;
                    y = anchorRect.Center.Y - h / 2.0 + verticalOffset;
                    edge = MorphingToolTipEdge.None;
                    break;
                case PlacementMode.Pointer:
                    (x, y, edge) = PlaceNearPointer(pointerPos, w, h, horizontalOffset, verticalOffset, workArea);
                    break;
                case PlacementMode.TopEdgeAlignedLeft:
                    x = anchorRect.Left + horizontalOffset;
                    (y, edge) = PlaceAboveWithBottomFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
                case PlacementMode.TopEdgeAlignedRight:
                    x = anchorRect.Right - w + horizontalOffset;
                    (y, edge) = PlaceAboveWithBottomFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
                case PlacementMode.BottomEdgeAlignedLeft:
                    x = anchorRect.Left + horizontalOffset;
                    (y, edge) = PlaceBelowWithTopFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
                case PlacementMode.BottomEdgeAlignedRight:
                    x = anchorRect.Right - w + horizontalOffset;
                    (y, edge) = PlaceBelowWithTopFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
                case PlacementMode.LeftEdgeAlignedTop:
                    (x, edge) = PlaceLeftWithRightFlip(anchorRect, w, DefaultGap, horizontalOffset, workArea);
                    y = anchorRect.Top + verticalOffset;
                    break;
                case PlacementMode.LeftEdgeAlignedBottom:
                    (x, edge) = PlaceLeftWithRightFlip(anchorRect, w, DefaultGap, horizontalOffset, workArea);
                    y = anchorRect.Bottom - h + verticalOffset;
                    break;
                case PlacementMode.RightEdgeAlignedTop:
                    (x, edge) = PlaceRightWithLeftFlip(anchorRect, w, DefaultGap, horizontalOffset, workArea);
                    y = anchorRect.Top + verticalOffset;
                    break;
                case PlacementMode.RightEdgeAlignedBottom:
                    (x, edge) = PlaceRightWithLeftFlip(anchorRect, w, DefaultGap, horizontalOffset, workArea);
                    y = anchorRect.Bottom - h + verticalOffset;
                    break;
                default:
                    x = anchorRect.Center.X - w / 2.0 + horizontalOffset;
                    (y, edge) = PlaceAboveWithBottomFlip(anchorRect, h, DefaultGap, verticalOffset, workArea);
                    break;
            }
        }

        var clampedX = ClampAxis(x, w, workArea.Left + WorkAreaPadding, workArea.Right - WorkAreaPadding);
        var clampedY = ClampAxis(y, h, workArea.Top + WorkAreaPadding, workArea.Bottom - WorkAreaPadding);

        return new MorphingToolTipPlacementResult(new Point(clampedX, clampedY), edge);
    }

    public static bool ShouldGlide(Point fromCenter, Point toCenter) => Distance(fromCenter, toCenter) <= MaxGlideDistance;

    public static double ComputeGlideDurationMs(Point fromCenter, Point toCenter)
    {
        var t = Math.Clamp(Distance(fromCenter, toCenter) / MaxGlideDistance, 0.0, 1.0);
        return MinGlideDurationMs + (MaxGlideDurationMs - MinGlideDurationMs) * t;
    }

    public static double EaseOutCubic(double t)
    {
        var clamped = Math.Clamp(t, 0.0, 1.0);
        var inv = 1.0 - clamped;
        return 1.0 - inv * inv * inv;
    }

    private static (double Y, MorphingToolTipEdge Edge) PlaceBelowWithTopFlip(
        Rect anchorRect,
        double cardHeight,
        double gap,
        double verticalOffset,
        Rect workArea)
    {
        var belowY = anchorRect.Bottom + gap + verticalOffset;
        if (belowY + cardHeight > workArea.Bottom - WorkAreaPadding)
        {
            var aboveY = anchorRect.Top - gap - verticalOffset - cardHeight;
            if (aboveY >= workArea.Top + WorkAreaPadding)
            {
                return (aboveY, MorphingToolTipEdge.Top);
            }
        }

        return (belowY, MorphingToolTipEdge.Bottom);
    }

    private static (double Y, MorphingToolTipEdge Edge) PlaceAboveWithBottomFlip(
        Rect anchorRect,
        double cardHeight,
        double gap,
        double verticalOffset,
        Rect workArea)
    {
        var aboveY = anchorRect.Top - gap + verticalOffset - cardHeight;
        if (aboveY < workArea.Top + WorkAreaPadding)
        {
            var belowY = anchorRect.Bottom + gap - verticalOffset;
            if (belowY + cardHeight <= workArea.Bottom - WorkAreaPadding)
            {
                return (belowY, MorphingToolTipEdge.Bottom);
            }
        }

        return (aboveY, MorphingToolTipEdge.Top);
    }

    private static (double X, MorphingToolTipEdge Edge) PlaceLeftWithRightFlip(
        Rect anchorRect,
        double cardWidth,
        double gap,
        double horizontalOffset,
        Rect workArea)
    {
        var leftX = anchorRect.Left - gap - cardWidth + horizontalOffset;
        if (leftX < workArea.Left + WorkAreaPadding)
        {
            var rightX = anchorRect.Right + gap - horizontalOffset;
            if (rightX + cardWidth <= workArea.Right - WorkAreaPadding)
            {
                return (rightX, MorphingToolTipEdge.Right);
            }
        }

        return (leftX, MorphingToolTipEdge.Left);
    }

    private static (double X, MorphingToolTipEdge Edge) PlaceRightWithLeftFlip(
        Rect anchorRect,
        double cardWidth,
        double gap,
        double horizontalOffset,
        Rect workArea)
    {
        var rightX = anchorRect.Right + gap + horizontalOffset;
        if (rightX + cardWidth > workArea.Right - WorkAreaPadding)
        {
            var leftX = anchorRect.Left - gap - cardWidth - horizontalOffset;
            if (leftX >= workArea.Left + WorkAreaPadding)
            {
                return (leftX, MorphingToolTipEdge.Left);
            }
        }

        return (rightX, MorphingToolTipEdge.Right);
    }

    private static (double X, double Y, MorphingToolTipEdge Edge) PlaceNearPointer(
        Point pointerPos,
        double cardWidth,
        double cardHeight,
        double offsetX,
        double offsetY,
        Rect workArea)
    {
        var x = pointerPos.X + offsetX;
        if (x + cardWidth > workArea.Right - WorkAreaPadding)
        {
            var flippedX = pointerPos.X - offsetX - cardWidth;
            if (flippedX >= workArea.Left + WorkAreaPadding)
            {
                x = flippedX;
            }
        }

        var y = pointerPos.Y + offsetY;
        var edge = MorphingToolTipEdge.Bottom;
        if (y + cardHeight > workArea.Bottom - WorkAreaPadding)
        {
            var flippedY = pointerPos.Y - offsetY - cardHeight;
            if (flippedY >= workArea.Top + WorkAreaPadding)
            {
                y = flippedY;
                edge = MorphingToolTipEdge.Top;
            }
        }

        return (x, y, edge);
    }

    private static (double X, double Y, MorphingToolTipEdge Edge) PlaceAbovePointer(
        Point pointerPos,
        double cardWidth,
        double cardHeight,
        double offsetX,
        double gapAbove,
        Rect workArea)
    {
        var x = pointerPos.X + offsetX;
        if (x + cardWidth > workArea.Right - WorkAreaPadding)
        {
            var flippedX = pointerPos.X - offsetX - cardWidth;
            if (flippedX >= workArea.Left + WorkAreaPadding)
            {
                x = flippedX;
            }
        }

        var y = pointerPos.Y - gapAbove - cardHeight;
        var edge = MorphingToolTipEdge.Top;
        if (y < workArea.Top + WorkAreaPadding)
        {
            var flippedY = pointerPos.Y + PointerOffsetY;
            if (flippedY + cardHeight <= workArea.Bottom - WorkAreaPadding)
            {
                y = flippedY;
                edge = MorphingToolTipEdge.Bottom;
            }
        }

        return (x, y, edge);
    }

    private static double ClampAxis(double pos, double size, double min, double max)
    {
        var upper = max - size;
        if (upper < min)
        {
            return min;
        }

        return Math.Clamp(pos, min, upper);
    }

    private static double Distance(Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}