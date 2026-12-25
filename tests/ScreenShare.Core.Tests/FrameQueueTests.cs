using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class FrameQueueTests
{
    private static AccessUnit Key(long pts) => new(pts, new byte[] { 1, 2 }, true);

    private static AccessUnit Delta(long pts) => new(pts, new byte[] { 1 }, false);

    private static long[] Drain(FrameQueue queue)
    {
        var pts = new List<long>();
        while (queue.Reader.TryRead(out var unit))
        {
            pts.Add(unit.PtsUs);
        }

        return pts.ToArray();
    }

    [Fact]
    public void DepthAndCountersFollowTheFrames()
    {
        var queue = new FrameQueue(4);
        queue.Offer(Key(0));
        queue.Offer(Delta(1));
        Assert.Equal(2, queue.Depth);
        Assert.Equal(4, queue.Capacity);
        Assert.Equal(2, queue.Received);
        Assert.Equal(3, queue.Bytes);

        queue.Reader.TryRead(out _);
        Assert.Equal(1, queue.Depth);
    }

    [Fact]
    public void FirstRandomAccessUnit_IsAccepted_WithoutKeyframeRequest()
    {
        var queue = new FrameQueue();
        var requests = 0;
        queue.KeyframeRequested += () => requests++;

        queue.Offer(Key(0));
        queue.Offer(Delta(1));

        Assert.Equal(new long[] { 0L, 1L }, Drain(queue));
        Assert.Equal(0, requests);
    }

    [Fact]
    public void LeadingDeltaFrames_AreDropped_WithOneRequest()
    {
        var queue = new FrameQueue();
        var requests = 0;
        queue.KeyframeRequested += () => requests++;

        queue.Offer(Delta(0));
        queue.Offer(Delta(1));
        Assert.Empty(Drain(queue));
        Assert.Equal(1, requests);

        queue.Offer(Key(2));
        queue.Offer(Delta(3));

        Assert.Equal(new long[] { 2L, 3L }, Drain(queue));
        Assert.Equal(1, requests);
        Assert.Equal(2, queue.Discarded);
    }

    [Fact]
    public void WhenFull_DropsUntilTheNextRandomAccessUnit_AndRequestsOnce()
    {
        var queue = new FrameQueue(capacity: 3);
        var requests = 0;
        queue.KeyframeRequested += () => requests++;

        queue.Offer(Key(0));
        queue.Offer(Delta(1));
        queue.Offer(Delta(2));
        queue.Offer(Delta(3)); // queue full: dropped, request raised
        queue.Offer(Delta(4)); // still waiting: dropped, no second request

        Assert.Equal(1, requests);
        Assert.Equal(new long[] { 0L, 1L, 2L }, Drain(queue));

        queue.Offer(Delta(5)); // consumer caught up, but the chain is broken
        queue.Offer(Key(6));
        queue.Offer(Delta(7));

        Assert.Equal(new long[] { 6L, 7L }, Drain(queue));
        Assert.Equal(1, requests);
        Assert.Equal(1, queue.KeyframeRequests);
    }

    [Fact]
    public void RandomAccessUnitDroppedBecauseQueueIsFull_RequestsAgain()
    {
        var queue = new FrameQueue(capacity: 1);
        var requests = 0;
        queue.KeyframeRequested += () => requests++;

        queue.Offer(Key(0));
        queue.Offer(Delta(1)); // full: dropped, request 1
        queue.Offer(Key(2)); // a keyframe but still full: dropped, request 2

        Assert.Equal(2, requests);
        Assert.Equal(new long[] { 0L }, Drain(queue));
    }

    [Fact]
    public async Task Complete_EndsTheReader()
    {
        var queue = new FrameQueue();
        queue.Offer(Key(0));

        queue.Complete();

        Assert.Equal(0L, (await queue.Reader.ReadAsync(TestContext.Current.CancellationToken)).PtsUs);
        await queue.Reader.Completion.WaitAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void ZeroCapacity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameQueue(0));
    }
}
