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

// Keeps the client area in the video's shape, so the player draws no bars.
public static class AspectLimit
{
    public static int Width(int clientHeight, int videoWidth, int videoHeight) =>
        (int)Math.Round((double)clientHeight * videoWidth / videoHeight);

    public static int Height(int clientWidth, int videoWidth, int videoHeight) =>
        (int)Math.Round((double)clientWidth * videoHeight / videoWidth);

    // The video's own height, so the picture is never scaled down. Less when the screen (max) is too small
    // for that, and never narrower than Windows allows a window to be.
    public static int MinHeight(
        int videoWidth, int videoHeight, int maxClientWidth, int maxClientHeight, int windowsMinWidth)
    {
        var fits = Math.Min(videoHeight, Math.Min(maxClientHeight, Height(maxClientWidth, videoWidth, videoHeight)));
        return Math.Max(fits, Height(windowsMinWidth, videoWidth, videoHeight));
    }

    // current = the outer rectangle now, proposed = where the drag wants it; frame = outer minus client size.
    // The height sets the width. A side edge cannot widen past the video at the current height;
    // dragged inwards it shrinks the whole window. Top, bottom and corners follow the dragged height.
    public static Bounds Apply(
        SizingEdge edge, Bounds current, Bounds proposed, int frameWidth, int frameHeight,
        int videoWidth, int videoHeight, int minClientHeight)
    {
        int width, height;
        if (edge is SizingEdge.Left or SizingEdge.Right)
        {
            var currentHeight = current.Bottom - current.Top - frameHeight;
            var limit = Width(currentHeight, videoWidth, videoHeight);
            width = Math.Min(proposed.Right - proposed.Left - frameWidth, limit);
            height = width == limit ? currentHeight : Height(width, videoWidth, videoHeight);
        }
        else
        {
            height = proposed.Bottom - proposed.Top - frameHeight;
            width = Width(height, videoWidth, videoHeight);
        }

        if (height < minClientHeight)
        {
            height = minClientHeight;
            width = Width(height, videoWidth, videoHeight);
        }

        var movesLeft = edge is SizingEdge.Left or SizingEdge.TopLeft or SizingEdge.BottomLeft;
        var movesTop = edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight;
        var left = movesLeft ? proposed.Right - width - frameWidth : proposed.Left;
        var top = movesTop ? proposed.Bottom - height - frameHeight : proposed.Top;
        return new Bounds(left, top, left + width + frameWidth, top + height + frameHeight);
    }
}
