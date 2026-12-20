using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Tests;

// Test double for the Android sender: connects over loopback TLS 1.3 without validating the
// certificate (like the real phone) and remembers the certificate hash for the pairing code.
internal sealed class FakePhone : IDisposable
{
    private readonly TcpClient _client = new();
    private readonly CancellationToken _ct;
    private SslStream? _stream;

    private FakePhone(CancellationToken ct) => _ct = ct;

    public byte[] CertSha256 { get; private set; } = [];

    private SslStream Stream => _stream ?? throw new InvalidOperationException("Not connected.");

    public static async Task<FakePhone> ConnectAsync(int port, CancellationToken ct)
    {
        var phone = new FakePhone(ct);
        await phone._client.ConnectAsync(IPAddress.Loopback, port, ct);
        var ssl = new SslStream(
            phone._client.GetStream(),
            leaveInnerStreamOpen: false,
            (_, certificate, _, _) =>
            {
                phone.CertSha256 = SHA256.HashData(certificate!.GetRawCertData());
                return true;
            });
        await ssl.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions
            {
                TargetHost = "screenshare.test",
                EnabledSslProtocols = SslProtocols.Tls13,
            },
            ct);
        phone._stream = ssl;
        return phone;
    }

    public static byte[] VideoPayload(long ptsUs, byte[] accessUnit)
    {
        var payload = new byte[8 + accessUnit.Length];
        BinaryPrimitives.WriteInt64BigEndian(payload, ptsUs);
        accessUnit.CopyTo(payload, 8);
        return payload;
    }

    public ValueTask SendAsync(FrameType type, ReadOnlyMemory<byte> payload) =>
        FrameCodec.WriteAsync(Stream, type, payload, _ct);

    public ValueTask SendAsync(FrameType type) => SendAsync(type, ReadOnlyMemory<byte>.Empty);

    public ValueTask SendHelloAsync(HelloMessage hello) => SendAsync(FrameType.Hello, hello.Serialize());

    // Next frame from the PC; fails the test if the PC closed instead.
    public async Task<Frame> ReadAsync()
    {
        var frame = await FrameCodec.ReadAsync(Stream, _ct);
        return frame ?? throw new EndOfStreamException("The PC closed the connection.");
    }

    // True when the PC has closed the connection (clean close or reset).
    public async Task<bool> IsClosedByPeerAsync()
    {
        try
        {
            return await FrameCodec.ReadAsync(Stream, _ct) is null;
        }
        catch (IOException)
        {
            return true;
        }
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _client.Dispose();
    }
}
