namespace ScreenShare.Core.Display;

// The window edge or corner being dragged; values are those of the Win32 WM_SIZING message.
public enum SizingEdge
{
    Left = 1,
    Right = 2,
    Top = 3,
    TopLeft = 4,
    TopRight = 5,
    Bottom = 6,
    BottomLeft = 7,
    BottomRight = 8,
}

public readonly record struct Bounds(int Left, int Top, int Right, int Bottom);

// Keeps the client area no taller than the video's shape, so there are never bars above and below.
// Wider than the video is allowed (bars at the sides).
public static class AspectLimit
{
    public static int MaxHeight(int clientWidth, int videoWidth, int videoHeight) =>
        (int)((long)clientWidth * videoHeight / videoWidth);

    // current = the outer rectangle now, proposed = where the drag wants it; frame = outer minus client size.
    // The drag just stops at the limit: a size the user is not reducing is never reduced for them.
    public static Bounds Apply(
        SizingEdge edge, Bounds current, Bounds proposed, int frameWidth, int frameHeight, int videoWidth, int videoHeight)
    {
        var height = proposed.Bottom - proposed.Top - frameHeight;
        var kept = Math.Min(height, current.Bottom - current.Top - frameHeight);

        // Rounded up, so that MaxHeight of the result is not below the height kept.
        var minWidth = (int)(((long)kept * videoWidth + videoHeight - 1) / videoHeight);
        var width = Math.Max(proposed.Right - proposed.Left - frameWidth, minWidth);
        height = Math.Min(height, MaxHeight(width, videoWidth, videoHeight));

        var movesLeft = edge is SizingEdge.Left or SizingEdge.TopLeft or SizingEdge.BottomLeft;
        var movesTop = edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight;
        var left = movesLeft ? proposed.Right - width - frameWidth : proposed.Left;
        var top = movesTop ? proposed.Bottom - height - frameHeight : proposed.Top;
        return new Bounds(left, top, left + width + frameWidth, top + height + frameHeight);
    }
}
