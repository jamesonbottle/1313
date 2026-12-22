using ScreenShare.Core.Display;
using ScreenShare.Core.Input;
using Xunit;

namespace ScreenShare.Core.Tests;

public sealed class PointerMapperTests
{
    [Fact]
    public void Exact_Fit_MapsCornersAndCenter()
    {
        Assert.Equal(new NormalizedPoint(0, 0), PointerMapper.Map(0, 0, 400, 200, new VideoShape(1920, 960)));
        Assert.Equal(new NormalizedPoint(65535, 65535), PointerMapper.Map(400, 200, 400, 200, new VideoShape(1920, 960)));
        Assert.Equal(new NormalizedPoint(32768, 32768), PointerMapper.Map(200, 100, 400, 200, new VideoShape(1920, 960)));
    }

    [Fact]
    public void Pillarbox_VideoNarrowerThanView_IsCentered()
    {
        // Portrait 100x200 video in a 400x200 view: video spans x 150..250.
        Assert.Equal(new NormalizedPoint(0, 0), PointerMapper.Map(150, 0, 400, 200, new VideoShape(100, 200)));
        Assert.Equal(new NormalizedPoint(65535, 65535), PointerMapper.Map(250, 200, 400, 200, new VideoShape(100, 200)));
        Assert.Equal(new NormalizedPoint(32768, 32768), PointerMapper.Map(200, 100, 400, 200, new VideoShape(100, 200)));
    }

    [Fact]
    public void Letterbox_VideoWiderThanView_IsCentered()
    {
        // 200x100 video in a 200x200 view: video spans y 50..150.
        Assert.Equal(new NormalizedPoint(0, 0), PointerMapper.Map(0, 50, 200, 200, new VideoShape(200, 100)));
        Assert.Equal(new NormalizedPoint(65535, 65535), PointerMapper.Map(200, 150, 200, 200, new VideoShape(200, 100)));
    }

    [Theory]
    [InlineData(149, 100)]
    [InlineData(251, 100)]
    [InlineData(200, -1)]
    [InlineData(200, 201)]
    public void PointOnTheBars_ReturnsNull(double x, double y) =>
        Assert.Null(PointerMapper.Map(x, y, 400, 200, new VideoShape(100, 200)));

    [Theory]
    [InlineData(0, 100, 0, 100)]
    [InlineData(100, 0, 100, 0)]
    public void EmptySizes_ReturnNull(double viewW, double viewH, int videoW, int videoH) =>
        Assert.Null(PointerMapper.Map(1, 1, viewW, viewH, new VideoShape(videoW, videoH)));

    [Fact]
    public void Wheel_UpIsPositive_OneNotchIsTenPercent()
    {
        Assert.Equal(6554, PointerMapper.WheelToDy(120));
        Assert.Equal(-6554, PointerMapper.WheelToDy(-120));
        Assert.Equal(0, PointerMapper.WheelToDy(0));
    }

    [Fact]
    public void Wheel_FastSpin_IsClamped()
    {
        Assert.Equal(short.MaxValue, PointerMapper.WheelToDy(120 * 20));
        Assert.Equal(short.MinValue, PointerMapper.WheelToDy(-120 * 20));
    }

    [Fact]
    public void Clamp_PutsAPointOnTheBarsOnTheVideoEdge()
    {
        // 100x200 video in a 300x200 view: bars 100 wide left and right.
        Assert.Equal(new NormalizedPoint(0, 0), PointerMapper.Map(10, -5, 300, 200, new VideoShape(100, 200), clamp: true));
        Assert.Equal(
            new NormalizedPoint(ushort.MaxValue, ushort.MaxValue),
            PointerMapper.Map(290, 250, 300, 200, new VideoShape(100, 200), clamp: true));
    }
}
