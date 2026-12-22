using System.Threading.Channels;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// One queue per session. Offer is called from a single thread (the session read loop).
public sealed class FrameQueue
{
    public const int DefaultCapacity = 16;

    // With audio, frames wait here for it: room for AudioQueue.Patience at 120 fps.
    public const int AudioCapacity = 64;
    private const int H264IdrNalType = 5;

    // IRAP pictures: BLA 16-18, IDR 19-20, CRA 21.
    private const int H265FirstIrapNalType = 16;
    private const int H265LastIrapNalType = 21;

    private readonly VideoCodec _codec;

    private readonly Channel<VideoSample> _channel;

    // Decoding must start on an IDR, so a new queue waits for one.
    private bool _waitingForKeyframe = true;
    private bool _keyframeRequested;
    private long _received;
    private long _bytes;
    private long _discarded;
    private long _keyframeRequests;
    private volatile Action<VideoSample>? _tap;

    public FrameQueue(int capacity = DefaultCapacity, VideoCodec codec = VideoCodec.H264)
    {
        _codec = codec;
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        _channel = Channel.CreateBounded<VideoSample>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false, // a replacement player may start while the old one winds down
            SingleWriter = true,
        });
    }

    // Raised once per drop episode, on the thread that calls Offer.
    public event Action? KeyframeRequested;

    public ChannelReader<VideoSample> Reader => _channel.Reader;

    public int Capacity { get; }

    // Frames waiting for the decoder right now.
    public int Depth => _channel.Reader.Count;

    // Counters for the on-screen stats; written by the read loop, read from any thread.
    public long Received => Interlocked.Read(ref _received);

    public long Bytes => Interlocked.Read(ref _bytes);

    // Frames not queued: waiting for an IDR after a drop, or the queue was full.
    public long Discarded => Interlocked.Read(ref _discarded);

    public long KeyframeRequests => Interlocked.Read(ref _keyframeRequests);

    // Debug hook: sees every received sample, before any dropping. Runs on the read loop; keep it fast.
    public Action<VideoSample>? Tap
    {
        get => _tap;
        set => _tap = value;
    }

    public void Offer(VideoSample sample)
    {
        _tap?.Invoke(sample);
        Interlocked.Increment(ref _received);
        Interlocked.Add(ref _bytes, sample.AccessUnit.Length);

        if (_waitingForKeyframe)
        {
            if (!ContainsKeyframe(sample.AccessUnit.Span, _codec))
            {
                Interlocked.Increment(ref _discarded);
                RequestKeyframeOnce();
                return;
            }

            _waitingForKeyframe = false;
            _keyframeRequested = false;
        }

        if (!_channel.Writer.TryWrite(sample))
        {
            Interlocked.Increment(ref _discarded);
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
        Interlocked.Increment(ref _keyframeRequests);
        KeyframeRequested?.Invoke();
    }

    private static ReadOnlySpan<byte> StartCode => [0, 0, 1];

    // Annex B scan: a NAL unit follows each 00 00 01. Its type is the low 5 bits of the next byte in H.264,
    // bits 1 to 6 in H.265.
    public static bool ContainsKeyframe(ReadOnlySpan<byte> accessUnit, VideoCodec codec = VideoCodec.H264)
    {
        while (true)
        {
            var at = accessUnit.IndexOf(StartCode);
            if (at < 0 || at + 3 >= accessUnit.Length)
            {
                return false;
            }

            var header = accessUnit[at + 3];
            var keyframe = codec == VideoCodec.H265
                ? ((header >> 1) & 0x3F) is >= H265FirstIrapNalType and <= H265LastIrapNalType
                : (header & 0x1F) == H264IdrNalType;
            if (keyframe)
            {
                return true;
            }

            accessUnit = accessUnit[(at + 3)..];
        }
    }
}
