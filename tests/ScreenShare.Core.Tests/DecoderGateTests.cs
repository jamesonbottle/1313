using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class DecoderGateTests
{
    private static readonly AccessUnit Key = new(0, new byte[] { 1 }, true);
    private static readonly AccessUnit Delta = new(0, new byte[] { 1 }, false);
    private static readonly AudioSample Sound = new(0, new byte[] { 1 });

    private static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);

    [Fact]
    public void DeltaFrames_AreRefused_UntilTheFirstRandomAccessUnit()
    {
        var gate = new DecoderGate();

        Assert.False(gate.TryAdmit(Delta, Ms(10), out _));
        Assert.True(gate.TryAdmit(Key, Ms(20), out var first));
        Assert.Equal(TimeSpan.Zero, first);
        Assert.True(gate.TryAdmit(Delta, Ms(53), out var second));
        Assert.Equal(Ms(33), second);
    }

    [Fact]
    public void Audio_IsAdmitted_OnceVideoHasStarted()
    {
        var gate = new DecoderGate(new PlaybackTimeline());

        Assert.False(gate.TryAdmit(Sound, Ms(5), out _));
        Assert.True(gate.TryAdmit(Key, Ms(10), out _));
        Assert.True(gate.TryAdmit(Sound, Ms(15), out _));
    }

    [Fact]
    public void Audio_IsRefused_WithoutASharedTimeline()
    {
        var gate = new DecoderGate();
        gate.TryAdmit(Key, Ms(10), out _);

        Assert.False(gate.TryAdmit(Sound, Ms(15), out _));
    }

    [Fact]
    public void Timestamps_StayStrictlyIncreasing_WhenTheClockStandsStill()
    {
        var gate = new DecoderGate();
        gate.TryAdmit(Key, Ms(5), out var first);
        gate.TryAdmit(Delta, Ms(5), out var second);
        gate.TryAdmit(Delta, Ms(5), out var third);

        Assert.True(second > first);
        Assert.True(third > second);
    }
}
