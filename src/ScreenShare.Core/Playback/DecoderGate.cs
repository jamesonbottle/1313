using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// What one decoder run is fed: nothing before the first IDR, then every frame, stamped with local time.
// The phone's ptsUs is not used: its clock drifts from the PC's and a live renderer drops late samples.
// One instance per decoder run; not thread-safe.
public sealed class DecoderGate
{
    private TimeSpan? _origin;
    private TimeSpan _last;

    // now = any monotonic clock. Timestamps start at zero and are strictly increasing.
    public bool TryAdmit(VideoSample sample, TimeSpan now, out TimeSpan timestamp, out bool keyframe)
    {
        keyframe = FrameQueue.ContainsIdr(sample.AccessUnit.Span);
        timestamp = TimeSpan.Zero;

        if (_origin is not { } origin)
        {
            if (!keyframe)
            {
                return false;
            }

            _origin = now;
            _last = TimeSpan.Zero;
            return true;
        }

        var elapsed = now - origin;
        _last = elapsed > _last ? elapsed : _last + TimeSpan.FromTicks(1);
        timestamp = _last;
        return true;
    }
}
