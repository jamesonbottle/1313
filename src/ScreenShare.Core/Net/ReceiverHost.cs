namespace ScreenShare.Core.Net;

// The listener, its advertisement and the encryption mode, changed together and only between sessions.
// Changed may fire on any thread; read the properties when handling it.
public sealed class ReceiverHost(TlsCertificate certificate, IServiceAdvertiser advertiser) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ReceiverServer? _server;
    private volatile int _port;
    private volatile bool _encrypted = true;
    private volatile bool _switching;
    private volatile bool _inSession;
    private bool _disposed;

    // The mode asked for last: the listener's mode, or the one that failed to start.
    public bool Encrypted => _encrypted;

    // 0 = not listening.
    public int Port => _port;

    public bool Switching => _switching;

    public bool CanSwitch => !_switching && !_inSession;

    public event Action? Changed;

    // Raised before the session runs; attach ConsentRequested and Ended here.
    public event Action<ReceiverSession>? SessionStarted;

    // Starts listening in the given mode, replacing the current listener. A no-op during a session or
    // when already listening in that mode. Throws if listening or advertising fails.
    public async Task SwitchAsync(bool encrypted)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed || _inSession || (_server is not null && encrypted == _encrypted))
            {
                return;
            }

            _switching = true;
            _encrypted = encrypted;
            Changed?.Invoke();
            await CloseAsync().ConfigureAwait(false);

            var server = new ReceiverServer(certificate, encrypted: encrypted);
            server.SessionStarted += OnSessionStarted;
            server.Start();
            _server = server;
            _port = server.Port;
            Changed?.Invoke();

            await advertiser.RegisterAsync(server.Port, encrypted).ConfigureAwait(false);
        }
        finally
        {
            _switching = false;
            _gate.Release();
            Changed?.Invoke();
        }
    }

    // Withdraws the advertisement, then ends the session (Bye) and stops listening.
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            await CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task CloseAsync()
    {
        _port = 0;
        try
        {
            await advertiser.UnregisterAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The listener must still close; a stale record is replaced by the next registration
            // or ends with the process.
        }

        if (_server is { } server)
        {
            _server = null;
            await server.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void OnSessionStarted(ReceiverSession session)
    {
        _inSession = true;
        session.Ended += _ =>
        {
            _inSession = false;
            Changed?.Invoke();
        };
        Changed?.Invoke();
        SessionStarted?.Invoke(session);
    }
}
