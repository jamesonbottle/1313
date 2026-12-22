using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class DecoderGateTests
{
    private static readonly VideoSample Idr = new(0, new byte[] { 0, 0, 1, 0x65, 1 }, Keyframe: true);
    private static readonly VideoSample Delta = new(0, new byte[] { 0, 0, 1, 0x41, 1 }, Keyframe: false);

    private static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);

    [Fact]
    public void DeltaFrames_AreRefused_UntilTheFirstIdr()
    {
        var gate = new DecoderGate();

        Assert.False(gate.TryAdmit(Delta, Ms(10), out _));
        Assert.True(gate.TryAdmit(Idr, Ms(20), out var first));
        Assert.Equal(TimeSpan.Zero, first);
        Assert.True(gate.TryAdmit(Delta, Ms(53), out var second));
        Assert.Equal(Ms(33), second);
    }

    [Fact]
    public void Timestamps_StayStrictlyIncreasing_WhenTheClockStandsStill()
    {
        var gate = new DecoderGate();
        gate.TryAdmit(Idr, Ms(5), out var first);
        gate.TryAdmit(Delta, Ms(5), out var second);
        gate.TryAdmit(Delta, Ms(5), out var third);

        Assert.True(second > first);
        Assert.True(third > second);
    }
}
