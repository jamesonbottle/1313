using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using ScreenShare.Core.Net;
using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;

namespace ScreenShare.App.Playback;

// One accepted session on screen: binds a DecoderRun to the player element and replaces it after a
// decode error. Create, use and dispose on the UI thread; events fire on it.
internal sealed class VideoPlayback : IDisposable
{
    private readonly MediaPlayerElement _element;
    private readonly ReceiverSession _session;
    private readonly HelloMessage _hello;
    private readonly DispatcherQueue _ui;
    private readonly RestartBudget _restarts = new(3, TimeSpan.FromSeconds(10));
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DecoderRun? _run;
    private long _played;
    private bool _disposed;

    public VideoPlayback(MediaPlayerElement element, ReceiverSession session, HelloMessage hello)
    {
        _element = element;
        _session = session;
        _hello = hello;
        _ui = element.DispatcherQueue;
    }

    // Samples handed to decoders over the whole session, for the on-screen stats.
    public long Played => Interlocked.Read(ref _played);

    public event Action? Playing;

    public event Action? Recovering;

    // Raised once, when the restart budget is spent; the owner ends the session.
    public event Action<string>? GaveUp;

    public void Start()
    {
        var run = new DecoderRun(_session.Frames, _hello, () => Interlocked.Increment(ref _played));
        run.Playing += () => OnUi(run, () => Playing?.Invoke());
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
        Release();
        if (!_restarts.TrySpend(_clock.Elapsed))
        {
            GaveUp?.Invoke(message);
            return;
        }

        _session.RequestKeyframe();
        Recovering?.Invoke();
        Start();
    }

    private void Release()
    {
        var run = _run;
        _run = null;
        _element.SetMediaPlayer(null);
        run?.Dispose();
    }
}
