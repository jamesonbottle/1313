using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class PlainTransportTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private static readonly byte[] Idr = [0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 2, 0, 0, 0, 1, 0x65, 3];

    private readonly TaskCompletionSource<(ReceiverSession Session, ConsentRequest Request)> _asked =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private TlsCertificate _certificate = null!;
    private ReceiverServer _server = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _certificate = TlsCertificate.CreateSelfSigned();
        _server = new ReceiverServer(_certificate, encrypted: false);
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

    [Fact]
    public async Task Hello_Consent_Accept_Video_WithoutTls_AndNoInput()
    {
        using var phone = new TcpClient();
        await phone.ConnectAsync(IPAddress.Loopback, _server.Port, Ct);
        var stream = phone.GetStream();
        // input: true must be ignored on a plaintext link.
        var hello = new HelloMessage("Pixel 9", 1080, 2400, 30, true, new byte[16]);
        await FrameCodec.WriteAsync(stream, FrameType.Hello, hello.Serialize(), Ct);

        var (session, request) = await _asked.Task.WaitAsync(Timeout, Ct);
        Assert.Null(request.Code);
        request.Allow();
        Assert.Equal(FrameType.Accept, (await FrameCodec.ReadAsync(stream, Ct))!.Value.Type);
        Assert.False(session.SendInput(new NavMessage(NavAction.Back)));

        await FrameCodec.WriteAsync(stream, FrameType.Video, FakePhone.VideoPayload(42, Idr), Ct);
        var sample = await session.Frames.Reader.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct);
        Assert.Equal(42L, sample.PtsUs);
    }

    [Fact]
    public async Task TlsClient_AgainstPlaintextListener_Fails()
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _server.Port, Ct);
        await using var ssl = new SslStream(client.GetStream(), false, (_, _, _, _) => true);

        await Assert.ThrowsAnyAsync<Exception>(
            () => ssl.AuthenticateAsClientAsync("screenshare.test").WaitAsync(Timeout, Ct));
        Assert.False(_asked.Task.IsCompleted);
    }
}
