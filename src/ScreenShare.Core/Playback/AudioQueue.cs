using System.Threading.Channels;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// One queue per session. AAC frames stand alone, so when it is full the oldest one goes.
public sealed class AudioQueue
{
    public const int Capacity = 16; // about a third of a second

    private readonly Channel<AudioSample> _channel = Channel.CreateBounded<AudioSample>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest });
    private long _received;

    public ChannelReader<AudioSample> Reader => _channel.Reader;

    public long Received => Interlocked.Read(ref _received);

    public void Offer(AudioSample sample)
    {
        Interlocked.Increment(ref _received);
        _channel.Writer.TryWrite(sample);
    }

    public void Complete() => _channel.Writer.TryComplete();
}
