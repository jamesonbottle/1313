using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Net;

// Listens for phones, does the TLS 1.3 handshake, and hands each connection to a ReceiverSession.
// One session at a time: a second phone gets Reject and is closed.
public sealed class ReceiverServer : IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    private readonly TlsCertificate _certificate;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ConcurrentDictionary<Task, bool> _handlers = new();
    private Task? _acceptLoop;
    private int _busy;

    // port 0 = let the OS choose; read Port after Start.
    public ReceiverServer(TlsCertificate certificate, int port = 0)
    {
        _certificate = certificate;
        _listener = TcpListener.Create(port);
    }

    public int Port => ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;

    // Raised before the session runs; attach ConsentRequested and Ended here.
    public event Action<ReceiverSession>? SessionStarted;

    public void Start()
    {
        _listener.Start();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_shutdown.Token));
    }

    public async ValueTask DisposeAsync()
    {
        _shutdown.Cancel();
        _listener.Stop();
        if (_acceptLoop is not null)
        {
            await _acceptLoop;
        }

        await Task.WhenAll(_handlers.Keys);
        _shutdown.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                var handler = HandleClientAsync(client, ct);
                _handlers[handler] = true;
                _ = handler.ContinueWith(t => _handlers.TryRemove(t, out _), TaskScheduler.Default);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Listener stopped.
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
                await HandshakeAsync(ssl, ct);

                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
                {
                    await RejectBusyAsync(ssl, ct);
                    return;
                }

                try
                {
                    var session = new ReceiverSession(ssl, _certificate.Sha256);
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
                // A failed handshake or a dropped socket only ends that one connection.
            }
        }
    }

    private static async Task RejectBusyAsync(SslStream ssl, CancellationToken ct)
    {
        await FrameCodec.WriteAsync(ssl, FrameType.Reject, ReadOnlyMemory<byte>.Empty, ct);

        // Closing with the phone's Hello still unread can reset the connection before it reads Reject,
        // so wait for the phone to close first (bounded).
        using var drain = CancellationTokenSource.CreateLinkedTokenSource(ct);
        drain.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            var buffer = new byte[256];
            while (await ssl.ReadAsync(buffer, drain.Token) > 0)
            {
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // Phone closed abruptly or did not close in time.
        }

        await ssl.DisposeAsync();
    }

    private async Task HandshakeAsync(SslStream ssl, CancellationToken ct)
    {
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
    }
}
