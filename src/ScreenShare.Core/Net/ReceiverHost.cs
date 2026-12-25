using ScreenShare.Core.Video;

namespace ScreenShare.Core.Net;

// The listener and its advertisement: started in that order, withdrawn in reverse.
public sealed class ReceiverHost(
    TlsCertificate certificate, IReadOnlySet<VideoCodec> decoders, IServiceAdvertiser advertiser) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ReceiverServer? _server;
    private bool _disposed;

    // 0 = not listening.
    public int Port => _server?.Port ?? 0;

    // Raised before the session runs; attach ConsentRequested and Ended here.
    public event Action<ReceiverSession>? SessionStarted;

    // Opens the listener. Throws if the port cannot be opened.
    public void Listen()
    {
        var server = new ReceiverServer(certificate, decoders);
        server.SessionStarted += session => SessionStarted?.Invoke(session);
        server.Start();
        _server = server;
    }

    // Publishes the listener; call after Listen. Throws if advertising fails.
    public async Task AdvertiseAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_disposed)
            {
                await advertiser.RegisterAsync(Port).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    // Withdraws the advertisement, then ends the session (Bye) and stops listening.
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            try
            {
                await advertiser.UnregisterAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The listener must still close; the record ends with the process.
            }

            if (_server is { } server)
            {
                _server = null;
                await server.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
