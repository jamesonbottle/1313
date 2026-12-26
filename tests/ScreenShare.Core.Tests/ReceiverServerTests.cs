using System.Threading.Channels;
using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class ReceiverServerTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    // SPS + PPS + IDR slice and a non-IDR slice, Annex B.
    private static readonly byte[] Idr = [0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 2, 0, 0, 0, 1, 0x65, 3];
    private static readonly byte[] Delta = [0, 0, 1, 0x41, 9];

    private readonly Channel<Tracked> _sessions = Channel.CreateUnbounded<Tracked>();
    private TlsCertificate _certificate = null!;
    private ReceiverServer _server = null!;
    private volatile bool _canDecodeHevc;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _certificate = TlsCertificate.CreateSelfSigned();
        _server = new ReceiverServer(_certificate);
        _server.SessionStarted += session =>
        {
            session.CanDecodeHevc = _canDecodeHevc;
            _sessions.Writer.TryWrite(new Tracked(session));
        };
        _server.Start();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _certificate.Dispose();
    }

    private static HelloMessage NewHello(bool input = false) =>
        new("Pixel 9", 1080, 2400, 30, input, Convert.FromHexString("a0a1a2a3a4a5a6a7a8a9aaabacadaeaf"));

    private async Task<Tracked> NextSessionAsync() =>
        await _sessions.Reader.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct);

    // Connects, sends Hello and waits until the PC asks for consent.
    private async Task<(FakePhone Phone, Tracked Session, ConsentRequest Request)> PhoneAskingForConsentAsync(
        bool input = false)
    {
        var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        await phone.SendHelloAsync(NewHello(input));
        var session = await NextSessionAsync();
        var request = await session.Consent.Task.WaitAsync(Timeout, Ct);
        return (phone, session, request);
    }

    [Fact]
    public async Task Hello_Consent_Accept_Video_Bye()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync();
        using var _ = phone;

        Assert.Equal("Pixel 9", request.PhoneName);
        Assert.Equal(PairingCode.Compute(phone.CertSha256, NewHello().Nonce), request.Code);
        request.Allow();

        Assert.Equal(FrameType.Accept, (await phone.ReadAsync()).Type);
        Assert.True(session.Session.Accepted);

        await phone.SendAsync(FrameType.Video, FakePhone.VideoPayload(42, Idr));
        var sample = await session.Session.Frames.Reader.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct);
        Assert.Equal(42L, sample.PtsUs);
        Assert.Equal(Idr, sample.AccessUnit.ToArray());

        await phone.SendAsync(FrameType.Bye);
        Assert.Null(await session.Ended.Task.WaitAsync(Timeout, Ct));
    }

    [Fact]
    public async Task Deny_SendsReject_ThenCloses()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync();
        using var _ = phone;

        request.Deny();

        Assert.Equal(FrameType.Reject, (await phone.ReadAsync()).Type);
        Assert.True(await phone.IsClosedByPeerAsync());
        Assert.Null(await session.Ended.Task.WaitAsync(Timeout, Ct));
        Assert.False(session.Session.Accepted);
    }

    [Fact]
    public async Task SecondPhone_WhileBusy_GetsReject()
    {
        var (first, firstSession, firstRequest) = await PhoneAskingForConsentAsync();
        using var _ = first;

        using var second = await FakePhone.ConnectAsync(_server.Port, Ct);
        await second.SendHelloAsync(NewHello());
        Assert.Equal(FrameType.Reject, (await second.ReadAsync()).Type);

        firstRequest.Deny();
        Assert.Null(await firstSession.Ended.Task.WaitAsync(Timeout, Ct));
    }

    [Fact]
    public async Task NewPhone_IsServed_AfterTheFirstSessionEnded()
    {
        var (first, firstSession, firstRequest) = await PhoneAskingForConsentAsync();
        using (first)
        {
            firstRequest.Deny();
            await firstSession.Ended.Task.WaitAsync(Timeout, Ct);
        }

        var (second, _, secondRequest) = await PhoneAskingForConsentAsync();
        using var __ = second;

        Assert.Equal("Pixel 9", secondRequest.PhoneName);
        secondRequest.Deny();
    }

    [Fact]
    public async Task PhoneLeavingDuringConsent_CancelsTheRequest()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync();

        phone.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.Decision);
        await session.Ended.Task.WaitAsync(Timeout, Ct);
    }

    [Fact]
    public async Task VideoBeforeHello_EndsWithProtocolError()
    {
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        var session = await NextSessionAsync();

        await phone.SendAsync(FrameType.Video, FakePhone.VideoPayload(0, Idr));

        var error = await session.Ended.Task.WaitAsync(Timeout, Ct);
        Assert.IsType<InvalidDataException>(error);
        Assert.False(session.Consent.Task.IsCompleted);
    }

    [Fact]
    public async Task InvalidHello_EndsWithProtocolError()
    {
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        var session = await NextSessionAsync();

        await phone.SendAsync(FrameType.Hello, "{\"proto\":2}"u8.ToArray());

        Assert.IsType<InvalidDataException>(await session.Ended.Task.WaitAsync(Timeout, Ct));
    }

    [Fact]
    public async Task SlowConsumer_TriggersRequestKeyframe()
    {
        var (phone, _, request) = await PhoneAskingForConsentAsync();
        using var __ = phone;
        request.Allow();
        Assert.Equal(FrameType.Accept, (await phone.ReadAsync()).Type);

        // Nobody reads Frames, so the queue (16) fills and the 17th frame is dropped.
        await phone.SendAsync(FrameType.Video, FakePhone.VideoPayload(0, Idr));
        for (var i = 1; i <= 16; i++)
        {
            await phone.SendAsync(FrameType.Video, FakePhone.VideoPayload(i * 33_000L, Delta));
        }

        Assert.Equal(FrameType.RequestKeyframe, (await phone.ReadAsync()).Type);
    }

    [Fact]
    public async Task Stop_SendsBye_AndEndsNormally()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync();
        using var _ = phone;
        request.Allow();
        Assert.Equal(FrameType.Accept, (await phone.ReadAsync()).Type);

        session.Session.Stop();

        Assert.Equal(FrameType.Bye, (await phone.ReadAsync()).Type);
        Assert.Null(await session.Ended.Task.WaitAsync(Timeout, Ct));
    }

    [Fact]
    public async Task Stop_SendsQueuedInput_BeforeBye()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync(input: true);
        using var _ = phone;
        request.Allow();
        Assert.Equal(FrameType.Accept, (await phone.ReadAsync()).Type);

        Assert.True(session.Session.SendInput(new PointerMessage(PointerAction.Up, 1, 2)));
        session.Session.Stop();

        var pointer = await phone.ReadAsync();
        Assert.Equal(FrameType.Pointer, pointer.Type);
        Assert.Equal(new byte[] { 2, 0, 1, 0, 2 }, pointer.Payload);
        Assert.Equal(FrameType.Bye, (await phone.ReadAsync()).Type);
        Assert.Null(await session.Ended.Task.WaitAsync(Timeout, Ct));
    }

    [Fact]
    public async Task RequestKeyframe_ReachesPhone_AfterAccept()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync();
        using var _ = phone;
        request.Allow();
        Assert.Equal(FrameType.Accept, (await phone.ReadAsync()).Type);

        session.Session.RequestKeyframe();

        Assert.Equal(FrameType.RequestKeyframe, (await phone.ReadAsync()).Type);
    }

    [Fact]
    public async Task SendInput_ReachesPhone_InOrder_WhenHelloAllowsInput()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync(input: true);
        using var _ = phone;
        request.Allow();
        Assert.Equal(FrameType.Accept, (await phone.ReadAsync()).Type);

        Assert.True(session.Session.SendInput(new PointerMessage(PointerAction.Down, 1, 2)));
        Assert.True(session.Session.SendInput(new ScrollMessage(3, 4, -5)));
        Assert.True(session.Session.SendInput(new NavMessage(NavAction.Home)));

        var pointer = await phone.ReadAsync();
        Assert.Equal(FrameType.Pointer, pointer.Type);
        Assert.Equal(new byte[] { 0, 0, 1, 0, 2 }, pointer.Payload);
        var scroll = await phone.ReadAsync();
        Assert.Equal(FrameType.Scroll, scroll.Type);
        Assert.Equal(new byte[] { 0, 3, 0, 4, 0xFF, 0xFB }, scroll.Payload);
        var nav = await phone.ReadAsync();
        Assert.Equal(FrameType.Nav, nav.Type);
        Assert.Equal(new byte[] { 1 }, nav.Payload);
    }

    [Fact]
    public async Task SendInput_Refused_WhenHelloInputIsFalse()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync(input: false);
        using var _ = phone;
        request.Allow();
        Assert.Equal(FrameType.Accept, (await phone.ReadAsync()).Type);

        Assert.False(session.Session.SendInput(new NavMessage(NavAction.Back)));

        session.Session.Stop();
        Assert.Equal(FrameType.Bye, (await phone.ReadAsync()).Type);
    }

    [Fact]
    public async Task SendInput_Refused_BeforeAccept()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync(input: true);
        using var _ = phone;

        Assert.False(session.Session.SendInput(new NavMessage(NavAction.Back)));

        request.Deny();
        Assert.Equal(FrameType.Reject, (await phone.ReadAsync()).Type);
    }

    // Per-session probes: the first consent request and the end of the session.
    private sealed class Tracked
    {
        public Tracked(ReceiverSession session)
        {
            Session = session;
            session.ConsentRequested += request => Consent.TrySetResult(request);
            session.Ended += error => Ended.TrySetResult(error);
        }

        public ReceiverSession Session { get; }

        public TaskCompletionSource<ConsentRequest> Consent { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<Exception?> Ended { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task Accept_NamesHevc_OnlyWhenOfferedAndDecodable(bool offered, bool decodable, bool hevc)
    {
        _canDecodeHevc = decodable;
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        await phone.SendHelloAsync(NewHello() with { Hevc = offered });
        var session = await NextSessionAsync();
        var request = await session.Consent.Task.WaitAsync(Timeout, Ct);
        Assert.Equal(hevc ? VideoCodec.Hevc : VideoCodec.H264, session.Session.Codec);
        request.Allow();

        var accept = await phone.ReadAsync();
        Assert.Equal(FrameType.Accept, accept.Type);
        Assert.Equal(hevc ? new byte[] { 1 } : Array.Empty<byte>(), accept.Payload.ToArray());
    }
}
