using System.Threading.Channels;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// One queue per session. Offer is called from a single thread (the session read loop).
public sealed class FrameQueue
{
    public const int DefaultCapacity = 16;
    private const int IdrNalType = 5;

    private readonly Channel<VideoSample> _channel;

    // Decoding must start on an IDR, so a new queue waits for one.
    private bool _waitingForKeyframe = true;
    private bool _keyframeRequested;

    public FrameQueue(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _channel = Channel.CreateBounded<VideoSample>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true,
        });
    }

    // Raised once per drop episode, on the thread that calls Offer.
    public event Action? KeyframeRequested;

    public ChannelReader<VideoSample> Reader => _channel.Reader;

    public void Offer(VideoSample sample)
    {
        if (_waitingForKeyframe)
        {
            if (!ContainsIdr(sample.AccessUnit.Span))
            {
                RequestKeyframeOnce();
                return;
            }

            _waitingForKeyframe = false;
            _keyframeRequested = false;
        }

        if (!_channel.Writer.TryWrite(sample))
        {
            _waitingForKeyframe = true;
            RequestKeyframeOnce();
        }
    }

    public void Complete() => _channel.Writer.TryComplete();

    private void RequestKeyframeOnce()
    {
        if (_keyframeRequested)
        {
            return;
        }

        _keyframeRequested = true;
        KeyframeRequested?.Invoke();
    }

    private static ReadOnlySpan<byte> StartCode => [0, 0, 1];

    // Annex B scan: a NAL unit follows each 00 00 01; its type is the low 5 bits of the next byte.
    private static bool ContainsIdr(ReadOnlySpan<byte> accessUnit)
    {
        while (true)
        {
            var at = accessUnit.IndexOf(StartCode);
            if (at < 0 || at + 3 >= accessUnit.Length)
            {
                return false;
            }

            if ((accessUnit[at + 3] & 0x1F) == IdrNalType)
            {
                return true;
            }

            accessUnit = accessUnit[(at + 3)..];
        }
    }
}
