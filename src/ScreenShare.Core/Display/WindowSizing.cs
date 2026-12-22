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

// The client sizes a window showing a video may have. All have the video's shape, so there are no bars,
// and one number, the height, picks one of them.
public readonly record struct WindowSizing(VideoShape Video, int MinHeight, int MaxHeight)
{
    // The smallest size is the video's own, the largest what the screen holds. A video larger than the
    // screen leaves only the largest. Windows' minimum width wins over both.
    public static WindowSizing Within(VideoShape video, int screenWidth, int screenHeight, int windowsMinWidth)
    {
        var fits = Math.Min(screenHeight, video.HeightFor(screenWidth));
        var min = Math.Max(Math.Min(video.Height, fits), video.HeightFor(windowsMinWidth));
        return new WindowSizing(video, min, Math.Max(fits, min));
    }

    public (int Width, int Height) Size(int height)
    {
        var allowed = Math.Clamp(height, MinHeight, MaxHeight);
        return (Video.WidthFor(allowed), allowed);
    }

    // proposed = the outer rectangle the drag asks for; startHeight = client height when the drag began;
    // frame = outer size minus client size. A side edge only narrows: it cannot widen past startHeight's
    // width, and inwards it takes the height along. Top, bottom and corners go by their height.
    public Bounds Drag(SizingEdge edge, Bounds proposed, int startHeight, int frameWidth, int frameHeight)
    {
        var wanted = edge is SizingEdge.Left or SizingEdge.Right
            ? Math.Min(startHeight, Video.HeightFor(proposed.Right - proposed.Left - frameWidth))
            : proposed.Bottom - proposed.Top - frameHeight;
        var (width, height) = Size(wanted);
        width += frameWidth;
        height += frameHeight;

        // The side opposite the dragged one stays put.
        var left = edge is SizingEdge.Left or SizingEdge.TopLeft or SizingEdge.BottomLeft
            ? proposed.Right - width
            : proposed.Left;
        var top = edge is SizingEdge.Top or SizingEdge.TopLeft or SizingEdge.TopRight
            ? proposed.Bottom - height
            : proposed.Top;
        return new Bounds(left, top, left + width, top + height);
    }
}
