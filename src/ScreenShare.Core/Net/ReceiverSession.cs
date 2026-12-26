using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Net;

// One phone connection: Hello, consent, Accept or Reject, then Video and Audio until Bye or close.
// Attach ConsentRequested and Ended before RunAsync starts. Events fire on thread-pool threads.
public sealed class ReceiverSession
{
    private static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ByeTimeout = TimeSpan.FromSeconds(1);

    private readonly Stream _stream;
    private readonly byte[]? _certSha256;
    private readonly CancellationTokenSource _stop = new();
    private readonly Outbox _outbox;
    private int _started;

    // certSha256 null = plaintext link: no pairing code, no input control.
    public ReceiverSession(Stream stream, byte[]? certSha256)
    {
        _stream = stream;
        _certSha256 = certSha256;
        _outbox = new Outbox(stream, _stop.Cancel);
        Frames = NewFrameQueue(FrameQueue.DefaultCapacity);
    }

    // Replaced once, on Hello, before ConsentRequested.
    public FrameQueue Frames { get; private set; }

    // Set before RunAsync: whether this PC can decode HEVC.
    public bool CanDecodeHevc { get; set; }

    // What Accept will name; chosen on Hello, before ConsentRequested.
    public VideoCodec Codec { get; private set; }

    // Stays empty when Hello announced no audio.
    public AudioQueue Audio { get; } = new();

    public HelloMessage? Hello { get; private set; }

    public bool Accepted { get; private set; }

    public bool Encrypted => _certSha256 is not null;

    // Control frames may be sent only after Accept, over TLS, and only if the phone allowed control.
    public bool InputAllowed => Accepted && Encrypted && Hello is { Input: true };

    // Queues a control frame; frames go out in the order queued. false = refused or session over.
    public bool SendInput(InputMessage message) => InputAllowed && _outbox.Post(message.Type, message.ToPayload());

    // Asks the phone for a keyframe (after a decode error). No-op unless accepted.
    public void RequestKeyframe()
    {
        if (Accepted)
        {
            _outbox.Post(FrameType.RequestKeyframe);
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
            // A failed write stops the session; report it as the reason.
            error ??= _outbox.Error;

            // Queued frames (a final pointer Up, a Reject) go out first, Bye last; a dead link gets nothing.
            var bye = Accepted && error is null && ct.IsCancellationRequested;
            await _outbox.CloseAsync(bye ? FrameType.Bye : null, error is null ? ByeTimeout : TimeSpan.Zero);

            Frames.Complete();
            Audio.Complete();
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

    private FrameQueue NewFrameQueue(int capacity)
    {
        var frames = new FrameQueue(capacity, Codec);
        frames.KeyframeRequested += () => _outbox.Post(FrameType.RequestKeyframe);
        return frames;
    }

    private async Task RunCoreAsync(CancellationToken ct)
    {
        var hello = await ReadHelloAsync(ct);
        if (hello is null)
        {
            return;
        }

        Hello = hello;
        Codec = hello.Hevc && CanDecodeHevc ? VideoCodec.Hevc : VideoCodec.H264;
        Frames = NewFrameQueue(hello.Audio is null ? FrameQueue.DefaultCapacity : FrameQueue.AudioCapacity);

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
            _outbox.Post(FrameType.Reject);
            return;
        }

        // Posted before Accepted is set, so no control frame can overtake it.
        _outbox.Post(FrameType.Accept, Codec == VideoCodec.Hevc ? new byte[] { 1 } : Array.Empty<byte>());
        Accepted = true;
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
                    break;
                case FrameType.Audio when Hello?.Audio is { } audio:
                    Audio.Offer(AudioSample.Parse(frame.Value.Payload, audio.Codec));
                    break;
                case FrameType.Bye:
                    return;
                default:
                    throw new InvalidDataException($"Unexpected {frame.Value.Type} frame from phone.");
            }

            read = FrameCodec.ReadAsync(_stream, ct).AsTask();
        }
    }
}
