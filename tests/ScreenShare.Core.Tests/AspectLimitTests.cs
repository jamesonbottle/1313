using ScreenShare.Core.Display;
using Xunit;

namespace ScreenShare.Core.Tests;

public sealed class AspectLimitTests
{
    // Video 1000x2000 (twice as tall as wide); frame 10 wide, 40 high.
    // Current window: client 500x800, so width may go down to 400 and height up to 1000.
    private static readonly Bounds Current = new(100, 100, 610, 940);

    private static Bounds Apply(SizingEdge edge, Bounds proposed) =>
        AspectLimit.Apply(edge, Current, proposed, 10, 40, 1000, 2000);

    [Fact]
    public void SizesWithinTheShapeAreUntouched()
    {
        var wider = new Bounds(100, 100, 1010, 940);
        var shorter = new Bounds(100, 100, 610, 540);

        Assert.Equal(wider, Apply(SizingEdge.Right, wider));
        Assert.Equal(shorter, Apply(SizingEdge.Bottom, shorter));
    }

    [Theory]
    [InlineData(SizingEdge.Right, 100, 510)]
    [InlineData(SizingEdge.BottomRight, 100, 510)]
    [InlineData(SizingEdge.Left, 200, 610)]
    [InlineData(SizingEdge.TopLeft, 200, 610)]
    public void NarrowingStopsAndLeavesTheHeight(SizingEdge edge, int left, int right)
    {
        var proposed = edge is SizingEdge.Left or SizingEdge.TopLeft
            ? Current with { Left = 450 }
            : Current with { Right = 250 };

        Assert.Equal(new Bounds(left, 100, right, 940), Apply(edge, proposed));
    }

    [Theory]
    [InlineData(SizingEdge.Bottom, 100, 1140)]
    [InlineData(SizingEdge.BottomRight, 100, 1140)]
    [InlineData(SizingEdge.Top, -100, 940)]
    [InlineData(SizingEdge.TopRight, -100, 940)]
    public void GrowingTallerStopsAndLeavesTheWidth(SizingEdge edge, int top, int bottom)
    {
        var proposed = edge is SizingEdge.Top or SizingEdge.TopRight
            ? Current with { Top = -500 }
            : Current with { Bottom = 2000 };

        Assert.Equal(new Bounds(100, top, 610, bottom), Apply(edge, proposed));
    }

    [Fact]
    public void ACornerShrinkingBothKeepsFollowingTheMouse()
    {
        // Client 250x400: narrower than the current height allows, but the height goes down with it.
        var proposed = new Bounds(100, 100, 360, 540);

        Assert.Equal(proposed, Apply(SizingEdge.BottomRight, proposed));
    }

    [Fact]
    public void RoundingNeverLeavesTheWindowTooTall()
    {
        var current = new Bounds(0, 0, 500, 1001);
        var limited = AspectLimit.Apply(SizingEdge.Right, current, current with { Right = 100 }, 0, 0, 864, 1920);

        Assert.Equal(1001, limited.Bottom);
        Assert.True(AspectLimit.MaxHeight(limited.Right, 864, 1920) >= 1001);
    }
}
