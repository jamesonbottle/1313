namespace ScreenShare.Core.Playback;

// The one mapping from the phone's ptsUs to local time, shared by audio and video so they stay in step.
// It follows the least delayed sample: the offset drops at once when a sample arrives sooner than
// expected, and rises slowly, to follow clock drift. A sample far behind re-anchors it.
// Not thread-safe; DecoderGate serializes the calls.
public sealed class PlaybackTimeline
{
    // Samples are stamped this far ahead, so ordinary network jitter does not make them late.
    public static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(80);

    private static readonly TimeSpan Reanchor = TimeSpan.FromMilliseconds(500);
    private const double Rise = 0.005; // seconds per second

    private TimeSpan? _offset;
    private TimeSpan _at;

    // now = a monotonic clock. The result can be behind now only by more jitter than Margin.
    public TimeSpan Map(long ptsUs, TimeSpan now)
    {
        var pts = TimeSpan.FromMicroseconds(ptsUs);
        var observed = now - pts;
        if (_offset is not { } offset || observed - offset > Reanchor)
        {
            offset = observed;
        }
        else
        {
            var risen = offset + (now - _at) * Rise;
            offset = observed < risen ? observed : risen;
        }

        _offset = offset;
        _at = now;
        return pts + offset + Margin;
    }
}
