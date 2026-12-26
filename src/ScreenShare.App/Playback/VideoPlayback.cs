using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using ScreenShare.Core.Net;
using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;

namespace ScreenShare.App.Playback;

// One accepted session on screen: binds a DecoderRun to the player element and replaces it after a
// decode error. An HEVC decoder can also stay silent, without an error: no picture a while after its
// first sample ends the playback too. Create, use and dispose on the UI thread; events fire on it.
internal sealed class VideoPlayback : IDisposable
{
    private readonly MediaPlayerElement _element;
    private readonly ReceiverSession _session;
    private readonly HelloMessage _hello;
    private readonly DispatcherQueue _ui;
    private readonly RestartBudget _restarts = new(3, TimeSpan.FromSeconds(10));
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private static readonly TimeSpan PictureTimeout = TimeSpan.FromSeconds(8);

    private readonly DispatcherQueueTimer _picture;
    private DecoderRun? _run;
    private long _fed;
    private long _rendered;
    private long _lagTicks;
    private bool _disposed;

    public VideoPlayback(MediaPlayerElement element, ReceiverSession session, HelloMessage hello)
    {
        _element = element;
        _session = session;
        _hello = hello;
        _ui = element.DispatcherQueue;
        _picture = _ui.CreateTimer();
        _picture.Interval = PictureTimeout;
        _picture.IsRepeating = false;
        _picture.Tick += (_, _) => GiveUp("The HEVC decoder shows no picture.");
    }

    public VideoCodec Codec => _session.Codec;

    // Counters for the on-screen stats, over the whole session. Fed and Rendered: from any thread.
    public long Fed => Interlocked.Read(ref _fed);

    public long Rendered => Interlocked.Read(ref _rendered);

    // Of the last rendered frame; null if no player has reported one.
    public TimeSpan? Lag => Rendered == 0 ? null : TimeSpan.FromTicks(Interlocked.Read(ref _lagTicks));

    // UI thread.
    public long DecodeErrors { get; private set; }

    public long Restarts { get; private set; }

    public int Width => _run?.Width ?? 0;

    public int Height => _run?.Height ?? 0;

    public event Action? Playing;

    public event Action? Recovering;

    // Raised once, when the restart budget is spent or HEVC shows nothing; the owner ends the session.
    public event Action<string>? GaveUp;

    public void Start()
    {
        DecoderRun? run = null;
        var shown = false; // UI thread
        var waiting = 0;
        run = new DecoderRun(
            _session.Frames,
            _session.Audio,
            _hello,
            Codec,
            () =>
            {
                Interlocked.Increment(ref _fed);
                if (Codec == VideoCodec.Hevc && Interlocked.Exchange(ref waiting, 1) == 0)
                {
                    OnUi(run!, () =>
                    {
                        if (!shown)
                        {
                            _picture.Start();
                        }
                    });
                }
            },
            lag =>
            {
                // Lag first: a reader that sees the count must see a lag.
                Interlocked.Exchange(ref _lagTicks, lag.Ticks);
                Interlocked.Increment(ref _rendered);
            });
        run.Playing += () => OnUi(run, () =>
        {
            shown = true;
            _picture.Stop();
            Playing?.Invoke();
        });
        run.Failed += message => OnUi(run, () => Recover(message));
        _run = run;
        _element.SetMediaPlayer(run.Player);
    }

    public void Dispose()
    {
        _disposed = true;
        Release();
    }

    // Events of a replaced or disposed run are ignored.
    private void OnUi(DecoderRun run, Action action) => _ui.TryEnqueue(() =>
    {
        if (!_disposed && _run == run)
        {
            action();
        }
    });

    // The old run goes first, so two decoders never read the queue together.
    private void Recover(string message)
    {
        DecodeErrors++;
        if (!_restarts.TrySpend(_clock.Elapsed))
        {
            GiveUp(message);
            return;
        }

        Release();

        Restarts++;
        _session.RequestKeyframe();
        Recovering?.Invoke();
        Start();
    }

    private void GiveUp(string message)
    {
        Release();
        GaveUp?.Invoke(message);
    }

    private void Release()
    {
        _picture.Stop();
        var run = _run;
        _run = null;
        _element.SetMediaPlayer(null);
        run?.Dispose();
    }
}
