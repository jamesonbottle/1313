using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Input;

public readonly record struct NormalizedPoint(ushort X, ushort Y);

// Maps a point in the player element to the phone's video frame. The video is drawn with a
// Uniform stretch, so bars can surround it; a point on the bars maps to nothing.
public static class PointerMapper
{
    private const double Max = ushort.MaxValue;
    // Absorbs floating point error at the video edge.
    private const double Epsilon = 1e-9;
    private const int WheelNotch = 120;

    // One wheel notch scrolls 10% of the screen height.
    private const int DyPerNotch = 6554;

    // clamp = a point on the bars maps to the nearest video edge instead of nothing.
    public static NormalizedPoint? Map(
        double x, double y, double viewWidth, double viewHeight, int videoWidth, int videoHeight, bool clamp = false)
    {
        if (viewWidth <= 0 || viewHeight <= 0 || videoWidth <= 0 || videoHeight <= 0)
        {
            return null;
        }

        var scale = Math.Min(viewWidth / videoWidth, viewHeight / videoHeight);
        var width = videoWidth * scale;
        var height = videoHeight * scale;
        var left = (viewWidth - width) / 2;
        var top = (viewHeight - height) / 2;
        var u = (x - left) / width;
        var v = (y - top) / height;
        if (!clamp && (u < -Epsilon || u > 1 + Epsilon || v < -Epsilon || v > 1 + Epsilon))
        {
            return null;
        }

        u = Math.Clamp(u, 0, 1);
        v = Math.Clamp(v, 0, 1);

        return new NormalizedPoint((ushort)Math.Round(u * Max), (ushort)Math.Round(v * Max));
    }

    // MouseWheelDelta is 120 per notch, positive = wheel up = finger moves down (dy > 0).
    public static short WheelToDy(int wheelDelta)
    {
        var dy = (long)wheelDelta * DyPerNotch / WheelNotch;
        return (short)Math.Clamp(dy, short.MinValue, short.MaxValue);
    }
}
