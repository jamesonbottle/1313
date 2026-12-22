using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class FrameQueueTests
{
    // SPS (0x67, type 7) + PPS (0x68, type 8) + IDR slice (0x65, type 5), 4-byte start codes.
    private static readonly byte[] Idr =
        [0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 2, 0, 0, 0, 1, 0x65, 3];

    // Non-IDR slice (0x41, type 1), 3-byte start code.
    private static readonly byte[] Delta = [0, 0, 1, 0x41, 9];

    // Parameter sets only, no slice.
    private static readonly byte[] ParameterSetsOnly = [0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 2];

    private static VideoSample Sample(long pts, byte[] accessUnit) => new(pts, accessUnit);

    [Fact]
    public void DepthCountsWaitingFrames()
    {
        var queue = new FrameQueue(4);
        queue.Offer(Sample(0, Idr));
        queue.Offer(Sample(1, Delta));
        Assert.Equal(2, queue.Depth);
        Assert.Equal(4, queue.Capacity);

        queue.Reader.TryRead(out _);
        Assert.Equal(1, queue.Depth);
    }

    private static long[] Drain(FrameQueue queue)
    {
        var pts = new List<long>();
        while (queue.Reader.TryRead(out var sample))
        {
            pts.Add(sample.PtsUs);
        }

        return pts.ToArray();
    }

    [Fact]
    public void FirstIdr_IsAccepted_WithoutKeyframeRequest()
    {
        var queue = new FrameQueue();
        var requests = 0;
        queue.KeyframeRequested += () => requests++;

        queue.Offer(Sample(0, Idr));
        queue.Offer(Sample(1, Delta));

        Assert.Equal(new long[] { 0L, 1L }, Drain(queue));
        Assert.Equal(0, requests);
    }

    [Fact]
    public void LeadingDeltaFrames_AreDropped_UntilIdr_WithOneRequest()
    {
        var queue = new FrameQueue();
        var requests = 0;
        queue.KeyframeRequested += () => requests++;

        queue.Offer(Sample(0, Delta));
        queue.Offer(Sample(1, Delta));
        Assert.Empty(Drain(queue));
        Assert.Equal(1, requests);

        queue.Offer(Sample(2, Idr));
        queue.Offer(Sample(3, Delta));

        Assert.Equal(new long[] { 2L, 3L }, Drain(queue));
        Assert.Equal(1, requests);
    }

    [Fact]
    public void WhenFull_DropsUntilNextIdr_AndRequestsKeyframeOnce()
    {
        var queue = new FrameQueue(capacity: 3);
        var requests = 0;
        queue.KeyframeRequested += () => requests++;

        queue.Offer(Sample(0, Idr));
        queue.Offer(Sample(1, Delta));
        queue.Offer(Sample(2, Delta));
        queue.Offer(Sample(3, Delta)); // queue full: dropped, request raised
        queue.Offer(Sample(4, Delta)); // still waiting for an IDR: dropped, no second request

        Assert.Equal(1, requests);
        Assert.Equal(new long[] { 0L, 1L, 2L }, Drain(queue));

        queue.Offer(Sample(5, Delta)); // consumer caught up but decoder needs an IDR first
        queue.Offer(Sample(6, Idr));
        queue.Offer(Sample(7, Delta));

        Assert.Equal(new long[] { 6L, 7L }, Drain(queue));
        Assert.Equal(1, requests);
    }

    [Fact]
    public void ParameterSetsWithoutSlice_AreNotAKeyframe()
    {
        var queue = new FrameQueue();

        queue.Offer(Sample(0, ParameterSetsOnly));

        Assert.Empty(Drain(queue));
    }

    [Fact]
    public void IdrDroppedBecauseQueueIsFull_RequestsAgain()
    {
        var queue = new FrameQueue(capacity: 1);
        var requests = 0;
        queue.KeyframeRequested += () => requests++;

        queue.Offer(Sample(0, Idr));
        queue.Offer(Sample(1, Delta)); // full: dropped, request 1
        queue.Offer(Sample(2, Idr)); // IDR but still full: dropped, request 2

        Assert.Equal(2, requests);
        Assert.Equal(new long[] { 0L }, Drain(queue));
    }

    [Fact]
    public async Task Complete_EndsTheReader()
    {
        var queue = new FrameQueue();
        queue.Offer(Sample(0, Idr));

        queue.Complete();

        Assert.Equal(0L, (await queue.Reader.ReadAsync(TestContext.Current.CancellationToken)).PtsUs);
        await queue.Reader.Completion.WaitAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(19, true)]
    [InlineData(20, true)]
    [InlineData(21, true)]
    [InlineData(1, false)]
    [InlineData(32, false)]
    public void H265_OnlyIrapPicturesAreKeyframes(int nalType, bool expected)
    {
        byte[] unit = [0, 0, 0, 1, (byte)(nalType << 1), 1, 9];

        Assert.Equal(expected, FrameQueue.ContainsKeyframe(unit, VideoCodec.H265));
    }

    [Fact]
    public void H265Queue_StartsOnAnH265Keyframe()
    {
        var queue = new FrameQueue(codec: VideoCodec.H265);

        queue.Offer(Sample(0, Idr)); // H.264 bytes: not an H.265 keyframe
        queue.Offer(Sample(1, [0, 0, 1, 19 << 1, 1, 9]));

        Assert.Equal(new long[] { 1L }, Drain(queue));
    }

    [Fact]
    public void ZeroCapacity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameQueue(0));
    }
}
