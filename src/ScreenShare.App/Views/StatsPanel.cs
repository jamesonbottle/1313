using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScreenShare.App.Playback;
using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using ScreenShare.Core.Stats;

namespace ScreenShare.App.Views;

// Refreshes the stats text once a second while a session plays. UI thread only.
internal sealed class StatsPanel
{
    private readonly TextBlock _text;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Func<StatsSample>? _read;
    private StatsSample? _last;

    public StatsPanel(TextBlock text)
    {
        _text = text;
        _timer.Tick += (_, _) => Refresh();
    }

    public void Start(FrameQueue frames, AudioQueue audio, AudioFormat? format, VideoCodec video, VideoPlayback playback)
    {
        _read = () => new StatsSample(
            _clock.Elapsed,
            frames.Received,
            frames.Bytes,
            playback.Fed,
            playback.Rendered,
            frames.Discarded,
            frames.KeyframeRequests,
            playback.DecodeErrors,
            playback.Restarts,
            frames.Depth,
            frames.Capacity,
            playback.Width,
            playback.Height,
            playback.Lag,
            format?.Bitrate,
            audio.Received,
            format?.Codec == AudioCodec.Opus ? "Opus" : "AAC",
            video == VideoCodec.H265 ? "H.265" : "H.264");
        _last = _read();
        _text.Text = "";
        _text.Visibility = Visibility.Visible;
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        _read = null;
        _text.Visibility = Visibility.Collapsed;
    }

    private void Refresh()
    {
        if (_read is null || _last is null)
        {
            return;
        }

        var now = _read();
        _text.Text = StatsReport.Format(_last, now);
        _last = now;
    }
}
