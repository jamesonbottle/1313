using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// What one decoder run is fed: nothing before the first video IDR, then every frame with its timestamp.
// Video alone is stamped with local time: the phone's clock drifts from the PC's and a live renderer drops
// late samples. With audio both streams go through one PlaybackTimeline instead, or they would drift apart.
// One instance per decoder run. Audio and video may be admitted from different threads.
public sealed class DecoderGate(PlaybackTimeline? shared = null, VideoCodec codec = VideoCodec.H264)
{
    private readonly Lock _lock = new();
    private TimeSpan? _origin;
    private TimeSpan? _lastVideo;
    private TimeSpan? _lastAudio;

    // now = any monotonic clock. Timestamps start near zero and are strictly increasing per stream.
    public bool TryAdmit(VideoSample sample, TimeSpan now, out TimeSpan timestamp, out bool keyframe)
    {
        keyframe = FrameQueue.ContainsKeyframe(sample.AccessUnit.Span, codec);
        lock (_lock)
        {
            timestamp = TimeSpan.Zero;
            if (_origin is null && !keyframe)
            {
                return false;
            }

            _origin ??= now;
            var at = now - _origin.Value;
            timestamp = Next(ref _lastVideo, shared?.Map(sample.PtsUs, at) ?? at);
            return true;
        }
    }

    // Only for a run with a shared timeline; refused until video has started.
    public bool TryAdmit(AudioSample sample, TimeSpan now, out TimeSpan timestamp)
    {
        lock (_lock)
        {
            timestamp = TimeSpan.Zero;
            if (shared is null || _origin is not { } origin)
            {
                return false;
            }

            timestamp = Next(ref _lastAudio, shared.Map(sample.PtsUs, now - origin));
            return true;
        }
    }

    private static TimeSpan Next(ref TimeSpan? last, TimeSpan wanted)
    {
        var next = last is { } previous && wanted <= previous ? previous + TimeSpan.FromTicks(1) : wanted;
        next = next < TimeSpan.Zero ? TimeSpan.Zero : next;
        last = next;
        return next;
    }
}
