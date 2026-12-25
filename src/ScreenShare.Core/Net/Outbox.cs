using System.Threading.Channels;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Net;

// The only writer of one session's stream: frames go out in the order posted, one at a time
// (SslStream rejects concurrent writes). Post never blocks and is safe from any thread.
public sealed class Outbox
{
    private readonly Channel<(FrameType Type, ReadOnlyMemory<byte> Payload)> _queue =
        Channel.CreateUnbounded<(FrameType, ReadOnlyMemory<byte>)>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _abort = new();
    private readonly Lock _gate = new();
    private readonly Stream _stream;
    private readonly Action _onFailed;
    private readonly Task _pump;

    // onFailed runs once, on a thread-pool thread, if a write fails; Error is set by then.
    public Outbox(Stream stream, Action onFailed)
    {
        _stream = stream;
        _onFailed = onFailed;
        _pump = Task.Run(PumpAsync);
    }

    public Exception? Error { get; private set; }

    // false = closed; the frame will not be sent.
    public bool Post(FrameType type, ReadOnlyMemory<byte> payload = default)
    {
        lock (_gate)
        {
            return _queue.Writer.TryWrite((type, payload));
        }
    }

    // Refuses further posts, appends `last` if given, and gives the queue `timeout` to drain.
    // What is still unsent after that is abandoned. Call once.
    public async Task CloseAsync(Frame? last, TimeSpan timeout)
    {
        lock (_gate)
        {
            if (last is { } frame)
            {
                _queue.Writer.TryWrite((frame.Type, frame.Payload));
            }

            _queue.Writer.TryComplete();
        }

        if (timeout > TimeSpan.Zero)
        {
            await Task.WhenAny(_pump, Task.Delay(timeout));
        }

        _abort.Cancel();
        await _pump;
        _abort.Dispose();
    }

    private async Task PumpAsync()
    {
        try
        {
            await foreach (var (type, payload) in _queue.Reader.ReadAllAsync(_abort.Token))
            {
                await FrameCodec.WriteAsync(_stream, type, payload, _abort.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Abandoned by CloseAsync.
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            Error = ex;
            _onFailed();
        }
    }
}
