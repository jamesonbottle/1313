using System.Diagnostics;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Playback;

// Debug aid: writes the video exactly as received to `<basePath>.h264` (Annex B) and one line per frame
// to `<basePath>.csv` (arrival ms, phone pts, size, IDR). Thread-safe; Write after Dispose does nothing.
public sealed class ClipRecorder : IDisposable
{
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly FileStream _video;
    private readonly StreamWriter _index;
    private bool _closed;

    public ClipRecorder(string basePath)
    {
        _video = File.Create(basePath + ".h264");
        _index = new StreamWriter(basePath + ".csv");
        _index.WriteLine("arrival_ms,pts_us,bytes,idr");
    }

    public void Write(VideoSample sample)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            var span = sample.AccessUnit.Span;
            _video.Write(span);
            _index.WriteLine($"{_clock.ElapsedMilliseconds},{sample.PtsUs},{span.Length},{(FrameQueue.ContainsIdr(span) ? 1 : 0)}");
        }
    }

    public void Dispose()
    {
        lock (_gate)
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
