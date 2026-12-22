using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class PlaybackTimelineTests
{
    private static TimeSpan Ms(double value) => TimeSpan.FromMilliseconds(value);

    private static TimeSpan Margin => PlaybackTimeline.Margin;

    [Fact]
    public void LateArrival_DoesNotMoveTheStamp_AndEarlyArrivalPullsItIn()
    {
        var timeline = new PlaybackTimeline();
        Assert.Equal(Margin, timeline.Map(0, Ms(0)));

        // 40 ms late: stamped by its pts, apart from the slow rise of the offset.
        var late = timeline.Map(100_000, Ms(140));
        Assert.InRange(late, Ms(100) + Margin, Ms(101) + Margin);

        // Arrives 30 ms sooner than the first one did: the offset follows at once.
        Assert.Equal(Ms(170) + Margin, timeline.Map(200_000, Ms(170)));
    }

    [Fact]
    public void AStall_ReanchorsAtOnce()
    {
        var timeline = new PlaybackTimeline();
        timeline.Map(0, Ms(0));

        Assert.Equal(Ms(2000) + Margin, timeline.Map(100_000, Ms(2000)));
    }

    [Fact]
    public void AudioAndVideoWithTheSamePts_GetTheSameStamp()
    {
        var gate = new DecoderGate(new PlaybackTimeline());
        var idr = new VideoSample(500_000, new byte[] { 0, 0, 1, 0x65, 1 }, Keyframe: true);
        var audio = new AudioSample(500_000, new byte[] { 0xFF, 0xF1 });

        Assert.False(gate.TryAdmit(audio, Ms(1), out _));
        Assert.True(gate.TryAdmit(idr, Ms(10), out var videoStamp));
        Assert.True(gate.TryAdmit(audio, Ms(10), out var audioStamp));
        Assert.Equal(videoStamp, audioStamp);
    }

    [Fact]
    public void WithoutASharedTimeline_AudioIsRefused()
    {
        var gate = new DecoderGate();
        gate.TryAdmit(new VideoSample(0, new byte[] { 0, 0, 1, 0x65, 1 }, Keyframe: true), Ms(0), out _);

        Assert.False(gate.TryAdmit(new AudioSample(0, new byte[] { 0xFF, 0xF1 }), Ms(5), out _));
    }
}
