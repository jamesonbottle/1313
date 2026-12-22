using System.Diagnostics;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// Debug aid: writes the video exactly as received to `<basePath>.h264` or `.h265` (Annex B) and one line per
// frame to `<basePath>.csv` (arrival ms, phone pts, size, keyframe). Thread-safe; Write after Dispose does nothing.
public sealed class ClipRecorder : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly VideoCodec _codec;
    private readonly FileStream _video;
    private readonly StreamWriter _index;
    private bool _closed;

    public ClipRecorder(string basePath, VideoCodec codec)
    {
        _codec = codec;
        _video = File.Create(basePath + (codec == VideoCodec.H265 ? ".h265" : ".h264"));
        _index = new StreamWriter(basePath + ".csv");
        _index.WriteLine("arrival_ms,pts_us,bytes,keyframe");
    }

    public void Write(VideoSample sample)
    {
        lock (_lock)
        {
            if (_closed)
            {
                return;
            }

            var span = sample.AccessUnit.Span;
            var keyframe = FrameQueue.ContainsKeyframe(span, _codec) ? 1 : 0;
            _video.Write(span);
            _index.WriteLine($"{_clock.ElapsedMilliseconds},{sample.PtsUs},{span.Length},{keyframe}");
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _video.Dispose();
            _index.Dispose();
        }
    }
}
