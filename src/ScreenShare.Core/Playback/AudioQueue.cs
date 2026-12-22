using System.Threading.Channels;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// One queue per session. AAC frames stand alone, so when it is full the oldest one goes.
// It also tells video how far audio has arrived: audio takes longer to reach the PC, so video waits for it.
public sealed class AudioQueue
{
    public const int Capacity = 16; // about a third of a second

    // Audio that stays away this long no longer holds video back.
    public static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(500);

    private readonly Channel<AudioSample> _channel = Channel.CreateBounded<AudioSample>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Lock _lock = new();
    private TaskCompletionSource _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _arrivedPtsUs = -1;
    private long _received;
    private bool _stalled;
    private bool _completed;

    public ChannelReader<AudioSample> Reader => _channel.Reader;

    public long Received => Interlocked.Read(ref _received);

    public void Offer(AudioSample sample)
    {
        Interlocked.Increment(ref _received);
        _channel.Writer.TryWrite(sample);
        lock (_lock)
        {
            _arrivedPtsUs = Math.Max(_arrivedPtsUs, sample.PtsUs);
            _stalled = false;
            Wake();
        }
    }

    public void Complete()
    {
        _channel.Writer.TryComplete();
        lock (_lock)
        {
            _completed = true;
            Wake();
        }
    }

    // Returns once audio captured at ptsUs or later has arrived, or the queue is complete. After waiting
    // Patience without any new audio it gives up, and stops waiting until audio arrives again.
    public async Task WaitForAsync(long ptsUs, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task arrival;
            lock (_lock)
            {
                if (_completed || _stalled || _arrivedPtsUs >= ptsUs)
                {
                    return;
                }

                arrival = _arrival.Task;
            }

            try
            {
                await arrival.WaitAsync(Patience, cancellationToken);
            }
            catch (TimeoutException)
            {
                lock (_lock)
                {
                    // Audio may have come in just as the time ran out.
                    if (!arrival.IsCompleted)
                    {
                        _stalled = true;
                    }
                }
            }
        }
    }

    // Call under the lock.
    private void Wake()
    {
        _arrival.TrySetResult();
        _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
