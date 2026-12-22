using ScreenShare.Core.Display;
using Xunit;

namespace ScreenShare.Core.Tests;

public sealed class VideoShapeTests
{
    private static readonly VideoShape Portrait = new(100, 200);

    [Fact]
    public void EachSideFollowsTheOther()
    {
        Assert.Equal(150, Portrait.WidthFor(300));
        Assert.Equal(300, Portrait.HeightFor(150));
    }

    [Fact]
    public void FitsCentredInAWiderOrTallerView()
    {
        Assert.Equal(new ViewArea(150, 0, 100, 200), Portrait.FitIn(400, 200));
        Assert.Equal(new ViewArea(0, 50, 100, 200), Portrait.FitIn(100, 300));
    }
}
