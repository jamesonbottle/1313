using ScreenShare.Core.Display;

namespace ScreenShare.Core.Input;

public readonly record struct NormalizedPoint(ushort X, ushort Y);

// Maps a point in the player element to the phone's video frame. In full screen bars surround the
// video; a point on them maps to nothing.
public static class PointerMapper
{
    private const double Max = ushort.MaxValue;
    // Absorbs floating point error at the video edge.
    private const double Epsilon = 1e-9;
    private const int WheelNotch = 120;

    // One wheel notch scrolls 10% of the screen height.
    private const int DyPerNotch = 6554;

    // clamp = a point outside the video maps to its nearest edge instead of nothing.
    public static NormalizedPoint? Map(
        double x, double y, double viewWidth, double viewHeight, VideoShape video, bool clamp = false)
    {
        if (viewWidth <= 0 || viewHeight <= 0 || video.Width <= 0 || video.Height <= 0)
        {
            return null;
        }

        var area = video.FitIn(viewWidth, viewHeight);
        var u = (x - area.Left) / area.Width;
        var v = (y - area.Top) / area.Height;
        if (!clamp && (u < -Epsilon || u > 1 + Epsilon || v < -Epsilon || v > 1 + Epsilon))
        {
            return null;
        }

        return new NormalizedPoint(Scale(u), Scale(v));
    }

    // MouseWheelDelta is 120 per notch, positive = wheel up = finger moves down (dy > 0).
    public static short WheelToDy(int wheelDelta)
    {
        var dy = (long)wheelDelta * DyPerNotch / WheelNotch;
        return (short)Math.Clamp(dy, short.MinValue, short.MaxValue);
    }

    private static ushort Scale(double share) => (ushort)Math.Round(Math.Clamp(share, 0, 1) * Max);
}
