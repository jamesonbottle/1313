namespace ScreenShare.Core.Display;

// A rectangle inside a view, in the view's units.
public readonly record struct ViewArea(double Left, double Top, double Width, double Height);

// The size of the phone's video in pixels, and the geometry that follows from it. Both sides positive.
public readonly record struct VideoShape(int Width, int Height)
{
    public int WidthFor(int height) => (int)Math.Round((double)height * Width / Height);

    public int HeightFor(int width) => (int)Math.Round((double)width * Height / Width);

    // Where a Uniform stretch draws the video in a view: centred, shape kept.
    public ViewArea FitIn(double viewWidth, double viewHeight)
    {
        var scale = Math.Min(viewWidth / Width, viewHeight / Height);
        var width = Width * scale;
        var height = Height * scale;
        return new ViewArea((viewWidth - width) / 2, (viewHeight - height) / 2, width, height);
    }
}
