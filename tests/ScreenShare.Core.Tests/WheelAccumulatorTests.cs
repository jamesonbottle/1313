using ScreenShare.Core.Input;
using Xunit;

namespace ScreenShare.Core.Tests;

public class WheelAccumulatorTests
{
    [Fact]
    public void SmallDeltas_AddUpToANotch()
    {
        var wheel = new WheelAccumulator();

        Assert.Equal(0, wheel.Add(50));
        Assert.Equal(0, wheel.Add(50));
        Assert.Equal(120, wheel.Add(50));
        Assert.Equal(-240, wheel.Add(-250));
    }

    [Fact]
    public void ReversingOrReset_DropsTheRemainder()
    {
        var wheel = new WheelAccumulator();

        wheel.Add(100);
        Assert.Equal(0, wheel.Add(-100));
        wheel.Reset();
        Assert.Equal(0, wheel.Add(-100));
    }
}
