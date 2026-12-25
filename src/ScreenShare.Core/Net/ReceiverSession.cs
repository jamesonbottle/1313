using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using ScreenShare.Core.Video;

namespace ScreenShare.Core.Net;

// One phone connection: Hello, then a refusal or the user's consent, then Video and Audio until Bye or close.
// Attach ConsentRequested and Ended before RunAsync starts. Events fire on thread-pool threads.
public sealed class ReceiverSession
{
    private static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ByeTimeout = TimeSpan.FromSeconds(1);

    private readonly Stream _stream;
    private readonly byte[]? _certSha256;
    private readonly IReadOnlySet<VideoCodec> _decoders;
    private readonly CancellationTokenSource _stop = new();
    private readonly Outbox _outbox;
    private FrameQueue? _frames;
    private int _byeReason = -1; // the first Stop's
    private int _started;

    // certSha256 null = plaintext link: no pairing code, no input control.
    // decoders = the codecs this PC can play.
    public ReceiverSession(Stream stream, byte[]? certSha256, IReadOnlySet<VideoCodec> decoders)
    {
        _stream = stream;
        _certSha256 = certSha256;
        _decoders = decoders;
        _outbox = new Outbox(stream, _stop.Cancel);
    }

    // Exists once Hello is set.
    public FrameQueue Frames => _frames ?? throw new InvalidOperationException("No Hello has been taken yet.");

    // Stays empty when Hello announced no audio.
    public AudioQueue Audio { get; } = new();

    // Set before ConsentRequested; stays null for a Hello that is refused.
    public HelloMessage? Hello { get; private set; }

    public bool Accepted { get; private set; }

    public bool Encrypted => _certSha256 is not null;

    // Control frames may be sent only after Accept, over TLS, and only if the phone allowed control.
    public bool InputAllowed => Accepted && Encrypted && Hello is { Input: true };

    // Queues a control frame; frames go out in the order queued. false = refused or session over.
    public bool SendInput(InputMessage message) => InputAllowed && _outbox.Post(message.Type, message.ToPayload());

    // Asks the phone for an IDR (after a decode error). No-op unless accepted.
    public void RequestKeyframe()
    {
        if (Accepted)
        {
            _outbox.Post(FrameType.RequestKeyframe);
        }
    }

    // Raised at most once, after Hello. With no subscriber the phone is rejected.
    public event Action<ConsentRequest>? ConsentRequested;

    // Raised once, last.
    public event Action<SessionEnd>? Ended;

    // Ends the session: sends Bye with the reason if the phone was accepted, then closes.
    public void Stop(ByeReason reason)
    {
        Interlocked.CompareExchange(ref _byeReason, (int)reason, -1);
        _stop.Cancel();
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("A session runs once.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var ct = linked.Token;
        SessionEnd end = new SessionEnd.Closed();
        try
        {
            end = await RunCoreAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Stop or server shutdown.
        }
        catch (Exception ex)
        {
            end = new SessionEnd.Broken(ex);
        }
        finally
        {
            // A failed write stops the session; it is then the reason.
            if (end is SessionEnd.Closed && _outbox.Error is { } failed)
            {
                end = new SessionEnd.Broken(failed);
            }

            // Queued frames (a final pointer Up, a Reject) go out first, Bye last; a dead link gets nothing.
            var broken = end is SessionEnd.Broken;
            Frame? bye = Accepted && !broken && ct.IsCancellationRequested
                ? new Frame(FrameType.Bye, [(byte)(_byeReason < 0 ? (int)ByeReason.Normal : _byeReason)])
                : null;
            await _outbox.CloseAsync(bye, broken ? TimeSpan.Zero : ByeTimeout);

            _frames?.Complete();
            Audio.Complete();
            try
            {
                await _stream.DisposeAsync();
            }
            catch (IOException)
            {
                // Closing a broken connection; nothing left to do.
            }

            Ended?.Invoke(end);
        }
    }

    private async Task<SessionEnd> RunCoreAsync(CancellationToken ct)
    {
        if (await ReadFirstAsync(ct) is not { } first)
        {
            return new SessionEnd.Closed();
        }

        HelloMessage hello;
        try
        {
            hello = HelloMessage.Parse(first.Payload);
        }
        catch (ProtocolVersionException)
        {
            return Refuse(RejectReason.ProtocolVersion, null);
        }

        // Before consent: the user is not asked about a session that could not show anything.
        var video = hello.Video;
        if (!_decoders.Contains(video.Codec))
        {
            return Refuse(RejectReason.NoH265Decoder, hello);
        }

        if (!video.Codec.CanDecode(video.Width, video.Height))
        {
            return Refuse(RejectReason.SizeNotDecodable, hello);
        }

        var frames = new FrameQueue(hello.Audio is null ? FrameQueue.DefaultCapacity : FrameQueue.AudioCapacity);
        frames.KeyframeRequested += () => _outbox.Post(FrameType.RequestKeyframe);
        _frames = frames;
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
            if (await read is not { } early)
            {
                return new SessionEnd.Closed();
            }

            return early.Type == FrameType.Bye
                ? EndedByPhone(early)
                : throw new InvalidDataException("Phone sent data before Accept.");
        }

        if (!await request.Decision)
        {
            PostReject(RejectReason.Denied);
            return new SessionEnd.Closed();
        }

        // Posted before Accepted is set, so no control frame can overtake it.
        _outbox.Post(FrameType.Accept);
        Accepted = true;
        return await ReceiveLoopAsync(hello, frames, read, ct);
    }

    private void PostReject(RejectReason reason) => _outbox.Post(FrameType.Reject, new[] { (byte)reason });

    private SessionEnd Refuse(RejectReason reason, HelloMessage? hello)
    {
        PostReject(reason);
        return new SessionEnd.Refused(reason, hello);
    }

    // The phone's Hello frame; null = it closed without sending one.
    private async Task<Frame?> ReadFirstAsync(CancellationToken ct)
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

        if (first is { } frame && frame.Type != FrameType.Hello)
        {
            throw new InvalidDataException($"Expected Hello, got {frame.Type}.");
        }

        return first;
    }

    private async Task<SessionEnd> ReceiveLoopAsync(
        HelloMessage hello, FrameQueue frames, Task<Frame?> read, CancellationToken ct)
    {
        while (true)
        {
            if (await read is not { } frame)
            {
                return new SessionEnd.Closed();
            }

            switch (frame.Type)
            {
                case FrameType.Video:
                    frames.Offer(AccessUnit.Parse(frame.Payload, hello.Video.Codec));
                    break;
                case FrameType.Audio when hello.Audio is { } audio:
                    Audio.Offer(AudioSample.Parse(frame.Payload, audio.Codec));
                    break;
                case FrameType.Bye:
                    return EndedByPhone(frame);
                default:
                    throw new InvalidDataException($"Unexpected {frame.Type} frame from phone.");
            }

            read = FrameCodec.ReadAsync(_stream, ct).AsTask();
        }
    }

    private static SessionEnd EndedByPhone(Frame bye)
    {
        if (bye.Payload is not [var reason])
        {
            throw new InvalidDataException("Bye needs a one byte reason.");
        }

        return (ByeReason)reason switch
        {
            ByeReason.Normal => new SessionEnd.Closed(),
            ByeReason.CaptureFailed => new SessionEnd.CaptureFailed(),
            _ => throw new InvalidDataException($"Unexpected Bye reason {reason} from phone."),
        };
    }
}
