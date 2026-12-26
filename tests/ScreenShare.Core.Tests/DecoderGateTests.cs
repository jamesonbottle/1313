using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class DecoderGateTests
{
    private static readonly VideoSample Idr = new(0, new byte[] { 0, 0, 1, 0x65, 1 });
    private static readonly VideoSample Delta = new(0, new byte[] { 0, 0, 1, 0x41, 1 });

    private static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);

    [Fact]
    public void DeltaFrames_AreRefused_UntilTheFirstIdr()
    {
        var gate = new DecoderGate();

        Assert.False(gate.TryAdmit(Delta, Ms(10), out _, out _));
        Assert.True(gate.TryAdmit(Idr, Ms(20), out var first, out var keyframe));
        Assert.True(keyframe);
        Assert.Equal(TimeSpan.Zero, first);
        Assert.True(gate.TryAdmit(Delta, Ms(53), out var second, out keyframe));
        Assert.False(keyframe);
        Assert.Equal(Ms(33), second);
    }

    [Fact]
    public void Timestamps_StayStrictlyIncreasing_WhenTheClockStandsStill()
    {
        var gate = new DecoderGate();
        gate.TryAdmit(Idr, Ms(5), out var first, out _);
        gate.TryAdmit(Delta, Ms(5), out var second, out _);
        gate.TryAdmit(Delta, Ms(5), out var third, out _);

        Assert.True(second > first);
        Assert.True(third > second);
    }

    [Fact]
    public void Hevc_GateOpensOnAnHevcKeyframe()
    {
        var gate = new DecoderGate(codec: VideoCodec.Hevc);

        Assert.False(gate.TryAdmit(Idr, Ms(1), out _, out _));
        Assert.True(gate.TryAdmit(new VideoSample(0, new byte[] { 0, 0, 1, 0x26, 1 }), Ms(2), out _, out var keyframe));
        Assert.True(keyframe);
    }
}
