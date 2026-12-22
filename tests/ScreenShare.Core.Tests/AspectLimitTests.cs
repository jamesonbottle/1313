using ScreenShare.Core.Display;
using Xunit;

namespace ScreenShare.Core.Tests;

public sealed class AspectLimitTests
{
    // Video 1000x2000; frame 10 wide, 40 high; current client 400x800, which is exactly its shape.
    private static readonly Bounds Current = new(100, 100, 510, 940);

    private static Bounds Apply(SizingEdge edge, Bounds proposed) =>
        AspectLimit.Apply(edge, Current, proposed, 10, 40, 1000, 2000, 120);

    [Theory]
    [InlineData(SizingEdge.Right)]
    [InlineData(SizingEdge.Left)]
    public void ASideEdgeCannotWidenPastTheVideo(SizingEdge edge)
    {
        var proposed = edge == SizingEdge.Left ? Current with { Left = -200 } : Current with { Right = 900 };

        Assert.Equal(Current, Apply(edge, proposed));
    }

    [Fact]
    public void ASideEdgeDraggedInwardsShrinksBothSides()
    {
        Assert.Equal(new Bounds(100, 100, 410, 740), Apply(SizingEdge.Right, Current with { Right = 410 }));
        Assert.Equal(new Bounds(200, 100, 510, 740), Apply(SizingEdge.Left, Current with { Left = 200 }));
    }

    [Theory]
    [InlineData(SizingEdge.Bottom, 100, 100, 610, 1140)]
    [InlineData(SizingEdge.BottomRight, 100, 100, 610, 1140)]
    public void TheWidthFollowsTheHeight(SizingEdge edge, int left, int top, int right, int bottom) =>
        Assert.Equal(new Bounds(left, top, right, bottom), Apply(edge, Current with { Bottom = 1140 }));

    [Fact]
    public void TheOppositeCornerStaysPut() =>
        Assert.Equal(new Bounds(0, -100, 510, 940), Apply(SizingEdge.TopLeft, Current with { Top = -100 }));

    [Fact]
    public void TheMinimumWidthKeepsTheShape() =>
        Assert.Equal(new Bounds(100, 100, 230, 380), Apply(SizingEdge.Bottom, Current with { Bottom = 200 }));
}
