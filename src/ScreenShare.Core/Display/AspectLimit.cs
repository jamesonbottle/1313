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

    // window = the proposed outer rectangle; frame = outer size minus client size.
    // A side edge stops getting narrower; every other edge and corner stops getting taller.
    public static Bounds Apply(
        SizingEdge edge, Bounds window, int frameWidth, int frameHeight, int videoWidth, int videoHeight)
    {
        var clientWidth = window.Right - window.Left - frameWidth;
        var clientHeight = window.Bottom - window.Top - frameHeight;
        var maxHeight = MaxHeight(clientWidth, videoWidth, videoHeight);
        if (clientHeight <= maxHeight)
        {
            return window;
        }

        if (edge is SizingEdge.Left or SizingEdge.Right)
        {
            // Rounded up, so that MaxHeight of the result is not below the height kept.
            var width = (int)(((long)clientHeight * videoWidth + videoHeight - 1) / videoHeight) + frameWidth;
            return edge == SizingEdge.Left
                ? window with { Left = window.Right - width }
                : window with { Right = window.Left + width };
        }

        var height = maxHeight + frameHeight;
        return edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight
            ? window with { Top = window.Bottom - height }
            : window with { Bottom = window.Top + height };
    }
}
