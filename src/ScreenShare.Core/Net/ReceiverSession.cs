using System.Threading.Channels;
using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Net;

// One phone connection: Hello, consent, Accept or Reject, then Video until Bye or close.
// Attach ConsentRequested and Ended before RunAsync starts. Events fire on thread-pool threads.
public sealed class ReceiverSession
{
    private static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ByeTimeout = TimeSpan.FromSeconds(1);

    private readonly Stream _stream;
    private readonly byte[]? _certSha256;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<InputMessage> _input =
        Channel.CreateUnbounded<InputMessage>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _pumpStop = new();
    private Task _inputPump = Task.CompletedTask;
    private bool _keyframeRequestPending;
    private int _started;

    // certSha256 null = plaintext link: no pairing code, no input control.
    public ReceiverSession(Stream stream, byte[]? certSha256)
    {
        _stream = stream;
        _certSha256 = certSha256;
        Frames = new FrameQueue();

        // Raised inside Offer on the read loop; the loop sends the frame once Offer returns.
        Frames.KeyframeRequested += () => _keyframeRequestPending = true;
    }

    public FrameQueue Frames { get; }

    public HelloMessage? Hello { get; private set; }

    public bool Accepted { get; private set; }

    public bool Encrypted => _certSha256 is not null;

    // Control frames may be sent only after Accept, over TLS, and only if the phone allowed control.
    public bool InputAllowed => Accepted && Encrypted && Hello is { Input: true };

    // Queues a control frame; frames go out in the order queued. false = refused or session over.
    public bool SendInput(InputMessage message) => InputAllowed && _input.Writer.TryWrite(message);

    // Asks the phone for an IDR (after a decode error). Fire and forget; no-op unless accepted.
    public void RequestKeyframe()
    {
        if (Accepted)
        {
            _ = TrySendKeyframeRequestAsync();
        }
    }

    // Raised once, after Hello. With no subscriber the phone is rejected.
    public event Action<ConsentRequest>? ConsentRequested;

    // Raised once, last. The argument is null for a normal end (Bye, close, Stop, shutdown).
    public event Action<Exception?>? Ended;

    // Ends the session: sends Bye if the phone was accepted, then closes.
    public void Stop() => _stop.Cancel();

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("A session runs once.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var ct = linked.Token;
        Exception? error = null;
        try
        {
            await RunCoreAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Stop or server shutdown: a normal end.
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            // Queued control frames (a final pointer Up) go out before Bye; a dead link gets no drain.
            _input.Writer.TryComplete();
            if (error is null)
            {
                await Task.WhenAny(_inputPump, Task.Delay(ByeTimeout));
            }

            _pumpStop.Cancel();
            await _inputPump;
            if (Accepted && error is null && ct.IsCancellationRequested)
            {
                await TrySayByeAsync();
            }

            Frames.Complete();
            try
            {
                await _stream.DisposeAsync();
            }
            catch (IOException)
            {
                // Closing a broken connection; nothing left to do.
            }

            Ended?.Invoke(error);
        }
    }

    private async Task RunCoreAsync(CancellationToken ct)
    {
        var hello = await ReadHelloAsync(ct);
        if (hello is null)
        {
            return;
        }

        Hello = hello;
        var code = _certSha256 is null ? null : PairingCode.Compute(_certSha256, hello.Nonce);
        var request = new ConsentRequest(hello.Name, code);
        var handler = ConsentRequested;
        if (handler is null)
        {
            request.Deny();
        }
        else
        {
            handler(request);
        }

        // Keep reading while the user decides, so a phone that leaves cancels the request.
        var read = FrameCodec.ReadAsync(_stream, ct).AsTask();
        _ = read.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        if (await Task.WhenAny(request.Decision, read) == read)
        {
            request.Cancel();
            var early = await read;
            if (early is not null && early.Value.Type != FrameType.Bye)
            {
                throw new InvalidDataException("Phone sent data before Accept.");
            }

            return;
        }

        if (!await request.Decision)
        {
            await SendAsync(FrameType.Reject, ReadOnlyMemory<byte>.Empty, ct);
            return;
        }

        await SendAsync(FrameType.Accept, ReadOnlyMemory<byte>.Empty, ct);
        Accepted = true;
        _inputPump = PumpInputAsync(_pumpStop.Token);
        await ReceiveLoopAsync(read, ct);
    }

    private async Task<HelloMessage?> ReadHelloAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HelloTimeout);
        Frame? first;
        try
        {
            first = await FrameCodec.ReadAsync(_stream, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("Phone sent no Hello.");
        }

        if (first is null)
        {
            return null;
        }

        if (first.Value.Type != FrameType.Hello)
        {
            throw new InvalidDataException($"Expected Hello, got {first.Value.Type}.");
        }

        return HelloMessage.Parse(first.Value.Payload);
    }

    private async Task ReceiveLoopAsync(Task<Frame?> read, CancellationToken ct)
    {
        while (true)
        {
            var frame = await read;
            if (frame is null)
            {
                return;
            }

            switch (frame.Value.Type)
            {
                case FrameType.Video:
                    Frames.Offer(VideoSample.Parse(frame.Value.Payload));
                    if (_keyframeRequestPending)
                    {
                        _keyframeRequestPending = false;
                        await SendAsync(FrameType.RequestKeyframe, ReadOnlyMemory<byte>.Empty, ct);
                    }

                    break;
                case FrameType.Bye:
                    return;
                default:
                    throw new InvalidDataException($"Unexpected {frame.Value.Type} frame from phone.");
            }

            read = FrameCodec.ReadAsync(_stream, ct).AsTask();
        }
    }

    // Sends queued control frames in order. Never throws: a broken link also ends the read loop.
    private async Task PumpInputAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var message in _input.Reader.ReadAllAsync(ct))
            {
                await SendAsync(message.Type, message.ToPayload(), ct);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Session ended or the phone left.
        }
    }

    // All writes go through here: SslStream allows one writer at a time.
    private async Task SendAsync(FrameType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await FrameCodec.WriteAsync(_stream, type, payload, ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task TrySendKeyframeRequestAsync()
    {
        try
        {
            await SendAsync(FrameType.RequestKeyframe, ReadOnlyMemory<byte>.Empty, _stop.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Session ended or the phone left.
        }
    }

    private async Task TrySayByeAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(ByeTimeout);
            await SendAsync(FrameType.Bye, ReadOnlyMemory<byte>.Empty, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The phone is already gone.
        }
    }
}
