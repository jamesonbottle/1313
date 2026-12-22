using ScreenShare.Core.Display;
using Xunit;

namespace ScreenShare.Core.Tests;

public sealed class WindowSizingTests
{
    // Video 1000x2000, heights 240 to 1600, frame 10 wide and 40 high; client 400x800 when the drag began.
    private static readonly WindowSizing Sizing = new(new VideoShape(1000, 2000), 240, 1600);
    private static readonly Bounds Start = new(100, 100, 510, 940);

    private static Bounds Drag(SizingEdge edge, Bounds proposed) => Sizing.Drag(edge, proposed, 800, 10, 40);

    [Fact]
    public void ASideEdgeCannotWidenPastTheStartingHeight()
    {
        Assert.Equal(Start, Drag(SizingEdge.Right, Start with { Right = 900 }));
        Assert.Equal(Start, Drag(SizingEdge.Left, Start with { Left = -200 }));
    }

    [Fact]
    public void ASideEdgeDraggedInwardsTakesTheHeightAlong()
    {
        Assert.Equal(new Bounds(100, 100, 410, 740), Drag(SizingEdge.Right, Start with { Right = 410 }));
        Assert.Equal(new Bounds(200, 100, 510, 740), Drag(SizingEdge.Left, Start with { Left = 200 }));
    }

    [Theory]
    [InlineData(SizingEdge.Bottom)]
    [InlineData(SizingEdge.BottomRight)]
    public void TheWidthFollowsTheHeight(SizingEdge edge) =>
        Assert.Equal(new Bounds(100, 100, 610, 1140), Drag(edge, Start with { Bottom = 1140 }));

    [Fact]
    public void TheOppositeCornerStaysPut() =>
        Assert.Equal(new Bounds(0, -100, 510, 940), Drag(SizingEdge.TopLeft, Start with { Top = -100 }));

    [Fact]
    public void EveryDragStopsAtTheMinimumAndTheMaximum()
    {
        Assert.Equal(new Bounds(100, 100, 230, 380), Drag(SizingEdge.Right, Start with { Right = 120 }));
        Assert.Equal(new Bounds(100, 100, 230, 380), Drag(SizingEdge.Bottom, Start with { Bottom = 200 }));
        Assert.Equal(new Bounds(100, 100, 910, 1740), Drag(SizingEdge.Bottom, Start with { Bottom = 3000 }));
    }

    [Theory]
    [InlineData(2000, 3000, 640, 3000)] // the video fits: from its size up to the screen
    [InlineData(2000, 500, 500, 500)] // screen too low
    [InlineData(144, 3000, 320, 320)] // screen too narrow
    public void TheRangeGoesFromTheVideoToTheScreen(int screenWidth, int screenHeight, int min, int max)
    {
        var sizing = WindowSizing.Within(new VideoShape(288, 640), screenWidth, screenHeight, 100);

        Assert.Equal((min, max), (sizing.MinHeight, sizing.MaxHeight));
    }
}
