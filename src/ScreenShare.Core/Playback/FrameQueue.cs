using System.Threading.Channels;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// One queue per session. Offer is called from a single thread (the session read loop).
// A decoder can start only at a random access unit: the queue starts at one and, when it is full, drops
// everything up to the next.
public sealed class FrameQueue
{
    public const int DefaultCapacity = 16;

    // With audio, frames wait here for it: room for AudioQueue.Patience at 120 fps.
    public const int AudioCapacity = 64;

    private readonly Channel<AccessUnit> _channel;
    private bool _waitingForRandomAccess = true;
    private bool _keyframeRequested;
    private long _received;
    private long _bytes;
    private long _discarded;
    private long _keyframeRequests;

    public FrameQueue(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        _channel = Channel.CreateBounded<AccessUnit>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false, // a replacement player may start while the old one winds down
            SingleWriter = true,
        });
    }

    // Raised once per drop episode, on the thread that calls Offer.
    public event Action? KeyframeRequested;

    public ChannelReader<AccessUnit> Reader => _channel.Reader;

    public int Capacity { get; }

    // Frames waiting for the decoder right now.
    public int Depth => _channel.Reader.Count;

    // Counters for the on-screen stats; written by the read loop, read from any thread.
    public long Received => Interlocked.Read(ref _received);

    public long Bytes => Interlocked.Read(ref _bytes);

    // Frames not queued: waiting for a random access unit after a drop, or the queue was full.
    public long Discarded => Interlocked.Read(ref _discarded);

    public long KeyframeRequests => Interlocked.Read(ref _keyframeRequests);

    public void Offer(AccessUnit unit)
    {
        Interlocked.Increment(ref _received);
        Interlocked.Add(ref _bytes, unit.Data.Length);

        if (_waitingForRandomAccess)
        {
            if (!unit.RandomAccess)
            {
                Discard();
                return;
            }

            _waitingForRandomAccess = false;
            _keyframeRequested = false;
        }

        if (!_channel.Writer.TryWrite(unit))
        {
            _waitingForRandomAccess = true;
            Discard();
        }
    }

    public void Complete() => _channel.Writer.TryComplete();

    private void Discard()
    {
        Interlocked.Increment(ref _discarded);
        if (_keyframeRequested)
        {
            return;
        }

        _keyframeRequested = true;
        Interlocked.Increment(ref _keyframeRequests);
        KeyframeRequested?.Invoke();
    }
}
