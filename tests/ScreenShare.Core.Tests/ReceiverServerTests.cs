using System.Threading.Channels;
using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;
using ScreenShare.Core.Video;
using Xunit;

namespace ScreenShare.Core.Tests;

public class ReceiverServerTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly Channel<Tracked> _sessions = Channel.CreateUnbounded<Tracked>();
    private TlsCertificate _certificate = null!;
    private ReceiverServer _server = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _certificate = TlsCertificate.CreateSelfSigned();
        _server = StartServer(TestVideo.BothDecoders);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _certificate.Dispose();
    }

    private ReceiverServer StartServer(IReadOnlySet<VideoCodec> decoders)
    {
        var server = new ReceiverServer(_certificate, decoders);
        server.SessionStarted += session => _sessions.Writer.TryWrite(new Tracked(session));
        server.Start();
        return server;
    }

    private static HelloMessage NewHello(VideoCodec codec, bool input = false, int width = 1080, int height = 1920) =>
        new(
            "Pixel 9",
            new VideoFormat(codec, width, height, 30),
            input,
            Convert.FromHexString("a0a1a2a3a4a5a6a7a8a9aaabacadaeaf"),
            null);

    private async Task<Tracked> NextSessionAsync() =>
        await _sessions.Reader.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct);

    // Connects, sends Hello and waits until the PC asks for consent.
    private async Task<(FakePhone Phone, Tracked Session, ConsentRequest Request)> PhoneAskingForConsentAsync(
        bool input = false, string codec = "h264")
    {
        var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        await phone.SendHelloAsync(NewHello(TestVideo.Codec(codec), input));
        var session = await NextSessionAsync();
        var request = await session.Consent.Task.WaitAsync(Timeout, Ct);
        return (phone, session, request);
    }

    private async Task<(FakePhone Phone, Tracked Session)> AcceptedPhoneAsync(bool input = false)
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync(input);
        request.Allow();
        Assert.Equal(FrameType.Accept, (await phone.ReadAsync()).Type);
        return (phone, session);
    }

    private static async Task<SessionEnd> EndOf(Tracked session) =>
        await session.Ended.Task.WaitAsync(Timeout, Ct);

    private static async Task AssertFrame(FakePhone phone, FrameType type, params byte[] payload)
    {
        var frame = await phone.ReadAsync();
        Assert.Equal(type, frame.Type);
        Assert.Equal(payload, frame.Payload);
    }

    [Theory]
    [InlineData("h264")]
    [InlineData("h265")]
    public async Task Hello_Consent_Accept_Video_Bye(string codec)
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync(codec: codec);
        using var _ = phone;

        Assert.Equal("Pixel 9", request.PhoneName);
        Assert.Equal(PairingCode.Compute(phone.CertSha256, NewHello(VideoCodec.H264).Nonce), request.Code);
        request.Allow();

        await AssertFrame(phone, FrameType.Accept);
        Assert.True(session.Session.Accepted);

        var key = TestVideo.Key(TestVideo.Codec(codec));
        await phone.SendAsync(FrameType.Video, FakePhone.VideoPayload(42, key));
        var unit = await session.Session.Frames.Reader.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct);
        Assert.Equal(42L, unit.PtsUs);
        Assert.Equal(key, unit.Data.ToArray());
        Assert.True(unit.RandomAccess);

        await phone.SendAsync(FrameType.Bye, new byte[] { 0 });
        Assert.IsType<SessionEnd.Closed>(await EndOf(session));
    }

    [Fact]
    public async Task Deny_SendsRejectWithReason1_ThenCloses()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync();
        using var _ = phone;

        request.Deny();

        await AssertFrame(phone, FrameType.Reject, 1);
        Assert.True(await phone.IsClosedByPeerAsync());
        Assert.IsType<SessionEnd.Closed>(await EndOf(session));
        Assert.False(session.Session.Accepted);
    }

    [Fact]
    public async Task SecondPhone_WhileBusy_GetsRejectWithReason2()
    {
        var (first, firstSession, firstRequest) = await PhoneAskingForConsentAsync();
        using var _ = first;

        using var second = await FakePhone.ConnectAsync(_server.Port, Ct);
        await second.SendHelloAsync(NewHello(VideoCodec.H264));
        await AssertFrame(second, FrameType.Reject, 2);

        firstRequest.Deny();
        Assert.IsType<SessionEnd.Closed>(await EndOf(firstSession));
    }

    [Fact]
    public async Task AnotherProtocolVersion_GetsRejectWithReason3_WithoutConsent()
    {
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        var session = await NextSessionAsync();

        await phone.SendAsync(FrameType.Hello, "{\"proto\":1}"u8.ToArray());

        await AssertFrame(phone, FrameType.Reject, 3);
        var end = Assert.IsType<SessionEnd.Refused>(await EndOf(session));
        Assert.Equal(RejectReason.ProtocolVersion, end.Reason);
        Assert.False(session.Consent.Task.IsCompleted);
    }

    [Fact]
    public async Task H265_WithoutADecoder_GetsRejectWithReason4_WithoutConsent()
    {
        await _server.DisposeAsync();
        _server = StartServer(TestVideo.H264DecoderOnly);
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        var session = await NextSessionAsync();

        await phone.SendHelloAsync(NewHello(VideoCodec.H265));

        await AssertFrame(phone, FrameType.Reject, 4);
        var end = Assert.IsType<SessionEnd.Refused>(await EndOf(session));
        Assert.Equal(RejectReason.NoH265Decoder, end.Reason);
        Assert.Equal(VideoCodec.H265, end.Hello?.Video.Codec);
        Assert.False(session.Consent.Task.IsCompleted);
    }

    [Fact]
    public async Task H265_LargerThanItsDecoder_GetsRejectWithReason5_WithoutConsent()
    {
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        var session = await NextSessionAsync();

        await phone.SendHelloAsync(NewHello(VideoCodec.H265, width: 1080, height: 2400));

        await AssertFrame(phone, FrameType.Reject, 5);
        var end = Assert.IsType<SessionEnd.Refused>(await EndOf(session));
        Assert.Equal(RejectReason.SizeNotDecodable, end.Reason);
        Assert.False(session.Consent.Task.IsCompleted);
    }

    [Fact]
    public async Task NewPhone_IsServed_AfterTheFirstSessionEnded()
    {
        var (first, firstSession, firstRequest) = await PhoneAskingForConsentAsync();
        using (first)
        {
            firstRequest.Deny();
            await EndOf(firstSession);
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
        await EndOf(session);
    }

    [Fact]
    public async Task VideoBeforeHello_EndsWithProtocolError()
    {
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        var session = await NextSessionAsync();

        await phone.SendAsync(FrameType.Video, FakePhone.VideoPayload(0, TestVideo.H264Key));

        var end = Assert.IsType<SessionEnd.Broken>(await EndOf(session));
        Assert.IsType<InvalidDataException>(end.Error);
        Assert.False(session.Consent.Task.IsCompleted);
    }

    [Fact]
    public async Task InvalidHello_EndsWithProtocolError()
    {
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        var session = await NextSessionAsync();

        await phone.SendAsync(FrameType.Hello, "{\"proto\":2}"u8.ToArray());

        var end = Assert.IsType<SessionEnd.Broken>(await EndOf(session));
        Assert.IsType<InvalidDataException>(end.Error);
    }

    [Fact]
    public async Task PhoneBye_WithCaptureFailed_IsReported()
    {
        var (phone, session) = await AcceptedPhoneAsync();
        using var _ = phone;

        await phone.SendAsync(FrameType.Bye, new byte[] { 2 });

        Assert.IsType<SessionEnd.CaptureFailed>(await EndOf(session));
    }

    // Empty, the PC's own reason, an unknown one, too long.
    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 3 })]
    [InlineData(new byte[] { 0, 0 })]
    public async Task PhoneBye_WithoutAValidReason_IsAProtocolError(byte[] payload)
    {
        var (phone, session) = await AcceptedPhoneAsync();
        using var _ = phone;

        await phone.SendAsync(FrameType.Bye, payload);

        var end = Assert.IsType<SessionEnd.Broken>(await EndOf(session));
        Assert.IsType<InvalidDataException>(end.Error);
    }

    [Fact]
    public async Task SlowConsumer_TriggersRequestKeyframe()
    {
        var (phone, _) = await AcceptedPhoneAsync();
        using var __ = phone;

        // Nobody reads Frames, so the queue (16) fills and the 17th frame is dropped.
        await phone.SendAsync(FrameType.Video, FakePhone.VideoPayload(0, TestVideo.H264Key));
        for (var i = 1; i <= 16; i++)
        {
            await phone.SendAsync(FrameType.Video, FakePhone.VideoPayload(i * 33_000L, TestVideo.H264Delta));
        }

        await AssertFrame(phone, FrameType.RequestKeyframe);
    }

    [Theory]
    [InlineData(ByeReason.Normal)]
    [InlineData(ByeReason.DecoderFailed)]
    public async Task Stop_SendsByeWithItsReason_AndEndsNormally(ByeReason reason)
    {
        var (phone, session) = await AcceptedPhoneAsync();
        using var _ = phone;

        session.Session.Stop(reason);

        await AssertFrame(phone, FrameType.Bye, (byte)reason);
        Assert.IsType<SessionEnd.Closed>(await EndOf(session));
    }

    [Fact]
    public async Task Stop_SendsQueuedInput_BeforeBye()
    {
        var (phone, session) = await AcceptedPhoneAsync(input: true);
        using var _ = phone;

        Assert.True(session.Session.SendInput(new PointerMessage(PointerAction.Up, 1, 2)));
        session.Session.Stop(ByeReason.Normal);

        await AssertFrame(phone, FrameType.Pointer, 2, 0, 1, 0, 2);
        await AssertFrame(phone, FrameType.Bye, 0);
        Assert.IsType<SessionEnd.Closed>(await EndOf(session));
    }

    [Fact]
    public async Task RequestKeyframe_ReachesPhone_AfterAccept()
    {
        var (phone, session) = await AcceptedPhoneAsync();
        using var _ = phone;

        session.Session.RequestKeyframe();

        await AssertFrame(phone, FrameType.RequestKeyframe);
    }

    [Fact]
    public async Task SendInput_ReachesPhone_InOrder_WhenHelloAllowsInput()
    {
        var (phone, session) = await AcceptedPhoneAsync(input: true);
        using var _ = phone;

        Assert.True(session.Session.SendInput(new PointerMessage(PointerAction.Down, 1, 2)));
        Assert.True(session.Session.SendInput(new ScrollMessage(3, 4, -5)));
        Assert.True(session.Session.SendInput(new NavMessage(NavAction.Home)));

        await AssertFrame(phone, FrameType.Pointer, 0, 0, 1, 0, 2);
        await AssertFrame(phone, FrameType.Scroll, 0, 3, 0, 4, 0xFF, 0xFB);
        await AssertFrame(phone, FrameType.Nav, 1);
    }

    [Fact]
    public async Task SendInput_Refused_WhenHelloInputIsFalse()
    {
        var (phone, session) = await AcceptedPhoneAsync(input: false);
        using var _ = phone;

        Assert.False(session.Session.SendInput(new NavMessage(NavAction.Back)));

        session.Session.Stop(ByeReason.Normal);
        await AssertFrame(phone, FrameType.Bye, 0);
    }

    [Fact]
    public async Task SendInput_Refused_BeforeAccept()
    {
        var (phone, session, request) = await PhoneAskingForConsentAsync(input: true);
        using var _ = phone;

        Assert.False(session.Session.SendInput(new NavMessage(NavAction.Back)));

        request.Deny();
        await AssertFrame(phone, FrameType.Reject, 1);
    }

    // Per-session probes: the first consent request and the end of the session.
    private sealed class Tracked
    {
        public Tracked(ReceiverSession session)
        {
            Session = session;
            session.ConsentRequested += request => Consent.TrySetResult(request);
            session.Ended += end => Ended.TrySetResult(end);
        }

        public ReceiverSession Session { get; }

        public TaskCompletionSource<ConsentRequest> Consent { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<SessionEnd> Ended { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
