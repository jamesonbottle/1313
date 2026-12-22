using ScreenShare.Core.Display;
using Xunit;

namespace ScreenShare.Core.Tests;

public sealed class AspectLimitTests
{
    // Video 1000x2000 (twice as tall as wide); frame 10 wide, 40 high; client 500 wide allows 1000 high.
    private static Bounds Apply(SizingEdge edge, Bounds window) => AspectLimit.Apply(edge, window, 10, 40, 1000, 2000);

    [Fact]
    public void WindowsWithinTheShapeAreUntouched()
    {
        var wide = new Bounds(0, 0, 1010, 540);
        var exact = new Bounds(0, 0, 510, 1040);

        Assert.Equal(wide, Apply(SizingEdge.Bottom, wide));
        Assert.Equal(exact, Apply(SizingEdge.Left, exact));
    }

    [Theory]
    [InlineData(SizingEdge.Bottom, 100, 100, 610, 1140)]
    [InlineData(SizingEdge.BottomRight, 100, 100, 610, 1140)]
    [InlineData(SizingEdge.BottomLeft, 100, 100, 610, 1140)]
    [InlineData(SizingEdge.Top, 100, 300, 610, 1340)]
    [InlineData(SizingEdge.TopLeft, 100, 300, 610, 1340)]
    [InlineData(SizingEdge.TopRight, 100, 300, 610, 1340)]
    public void HeightStopsAtTheShape(SizingEdge edge, int left, int top, int right, int bottom) =>
        Assert.Equal(new Bounds(left, top, right, bottom), Apply(edge, new Bounds(100, 100, 610, 1340)));

    [Theory]
    [InlineData(SizingEdge.Right, 100, 710)]
    [InlineData(SizingEdge.Left, 0, 610)]
    public void WidthStopsAtTheShape(SizingEdge edge, int left, int right) =>
        // Client 1200 high needs 600 of width.
        Assert.Equal(new Bounds(left, 100, right, 1340), Apply(edge, new Bounds(100, 100, 610, 1340)));

    [Fact]
    public void RoundingNeverLeavesTheWindowTooTall()
    {
        var limited = AspectLimit.Apply(SizingEdge.Right, new Bounds(0, 0, 100, 1001), 0, 0, 864, 1920);

        Assert.True(AspectLimit.MaxHeight(limited.Right, 864, 1920) >= 1001);
    }
}
