using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Net;

// Listens for phones, does the TLS 1.3 handshake (unless plaintext), and hands each connection to a ReceiverSession.
// One session at a time: a second phone gets Reject and is closed.
// The accept loop owns the listener and the connections; DisposeAsync only cancels it and waits.
public sealed class ReceiverServer : IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RejectTimeout = TimeSpan.FromSeconds(2);

    private readonly TlsCertificate _certificate;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _running;
    private int _port;
    private int _busy;

    // port 0 = let the OS choose; read Port after Start.
    // encrypted false = plaintext frames straight on TCP (docs/PROTOCOL.md "Encryption toggle").
    public ReceiverServer(TlsCertificate certificate, int port = 0, bool encrypted = true)
    {
        _certificate = certificate;
        Encrypted = encrypted;
        _listener = TcpListener.Create(port);
    }

    public int Port => _port;

    public bool Encrypted { get; }

    // Raised before the session runs; attach ConsentRequested and Ended here.
    public event Action<ReceiverSession>? SessionStarted;

    public void Start()
    {
        _listener.Start();
        _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        var ct = _shutdown.Token;
        _running = Task.Run(() => RunAsync(ct));
    }

    // Ends the running session (Bye), then closes the listener.
    public async ValueTask DisposeAsync()
    {
        _shutdown.Cancel();
        if (_running is null)
        {
            _listener.Stop();
        }
        else
        {
            await _running.ConfigureAwait(false);
        }

        _shutdown.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var connections = new List<Task>();
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                connections.RemoveAll(task => task.IsCompleted);
                connections.Add(ServeAsync(client, ct));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException)
        {
            // Shutting down, or the listener broke.
        }
        finally
        {
            _listener.Stop();
            await Task.WhenAll(connections);
        }
    }

    // Never throws: a failed handshake or a dropped socket only ends this one connection.
    private async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        // Leave the accept loop at once.
        await Task.Yield();
        using (client)
        {
            try
            {
                client.NoDelay = true;
                await using var stream = await OpenAsync(client, ct);
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
                {
                    await RejectAsync(stream, ct);
                    return;
                }

                try
                {
                    var session = new ReceiverSession(stream, Encrypted ? _certificate.Sha256 : null);
                    SessionStarted?.Invoke(session);
                    await session.RunAsync(ct);
                }
                finally
                {
                    Volatile.Write(ref _busy, 0);
                }
            }
            catch (Exception)
            {
                // See above.
            }
        }
    }

    private async Task<Stream> OpenAsync(TcpClient client, CancellationToken ct)
    {
        if (!Encrypted)
        {
            return client.GetStream();
        }

        var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        await ssl.AuthenticateAsServerAsync(
            new SslServerAuthenticationOptions
            {
                ServerCertificate = _certificate.Certificate,
                EnabledSslProtocols = SslProtocols.Tls13,
                ClientCertificateRequired = false,
            },
            timeout.Token);
        return ssl;
    }

    // Closing with the phone's Hello still unread can reset the connection before it reads Reject,
    // so wait for the phone to close first (bounded).
    private static async Task RejectAsync(Stream stream, CancellationToken ct)
    {
        await FrameCodec.WriteAsync(stream, FrameType.Reject, ReadOnlyMemory<byte>.Empty, ct);

        using var drain = CancellationTokenSource.CreateLinkedTokenSource(ct);
        drain.CancelAfter(RejectTimeout);
        var buffer = new byte[256];
        while (await stream.ReadAsync(buffer, drain.Token) > 0)
        {
        }
    }
}
