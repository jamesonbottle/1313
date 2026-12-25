using System.Net;
using System.Net.Sockets;
using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;
using ScreenShare.Core.Video;
using Xunit;

namespace ScreenShare.Core.Tests;

public class PlainTransportTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly TaskCompletionSource<(ReceiverSession Session, ConsentRequest Request)> _asked =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private TlsCertificate _certificate = null!;
    private ReceiverServer _server = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _certificate = TlsCertificate.CreateSelfSigned();
        _server = new ReceiverServer(_certificate, TestVideo.BothDecoders);
        _server.SessionStarted += session =>
            session.ConsentRequested += request => _asked.TrySetResult((session, request));
        _server.Start();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _certificate.Dispose();
    }

    private static HelloMessage NewHello(bool input) =>
        new("Pixel 9", new VideoFormat(VideoCodec.H264, 1080, 2400, 30), input, new byte[16], null);

    [Fact]
    public async Task Hello_Consent_Accept_Video_WithoutTls_AndNoInput()
    {
        using var phone = new TcpClient();
        await phone.ConnectAsync(IPAddress.Loopback, _server.Port, Ct);
        var stream = phone.GetStream();
        // input: true must be ignored on a plaintext link.
        await FrameCodec.WriteAsync(stream, FrameType.Hello, NewHello(input: true).Serialize(), Ct);

        var (session, request) = await _asked.Task.WaitAsync(Timeout, Ct);
        Assert.Null(request.Code);
        request.Allow();
        Assert.Equal(FrameType.Accept, (await FrameCodec.ReadAsync(stream, Ct))!.Value.Type);
        Assert.False(session.SendInput(new NavMessage(NavAction.Back)));

        await FrameCodec.WriteAsync(stream, FrameType.Video, FakePhone.VideoPayload(42, TestVideo.H264Key), Ct);
        var sample = await session.Frames.Reader.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct);
        Assert.Equal(42L, sample.PtsUs);
    }

    [Fact]
    public async Task SameListener_AlsoServesTls_WithAPairingCode()
    {
        using var phone = await FakePhone.ConnectAsync(_server.Port, Ct);
        await phone.SendHelloAsync(NewHello(input: false));

        var (session, request) = await _asked.Task.WaitAsync(Timeout, Ct);

        Assert.True(session.Encrypted);
        Assert.Equal(PairingCode.Compute(phone.CertSha256, new byte[16]), request.Code);
        request.Deny();
    }

    [Fact]
    public async Task UnknownFirstByte_IsClosedWithoutASession()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _server.Port, Ct);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 0x47 }, Ct);

        // A clean close or a reset, depending on the OS.
        try
        {
            Assert.Equal(0, await stream.ReadAsync(new byte[1], Ct).AsTask().WaitAsync(Timeout, Ct));
        }
        catch (IOException)
        {
        }

        Assert.False(_asked.Task.IsCompleted);
    }
}
