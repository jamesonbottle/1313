using Microsoft.UI.Xaml;
using ScreenShare.App.Discovery;
using ScreenShare.App.ViewModels;
using ScreenShare.Core.Net;

namespace ScreenShare.App;

public partial class App : Application
{
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);

    private TlsCertificate? _certificate;
    private ReceiverServer? _server;
    private DnsSdAdvertiser? _advertiser;
    private MainWindow? _window;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var viewModel = new MainViewModel(DnsSdAdvertiser.InstanceName);
        _window = new MainWindow(viewModel);
        _window.EncryptionChanged += encrypted => _ = RestartAsync(viewModel, encrypted);
        _window.Closed += (_, _) => Shutdown();
        _window.Activate();

        try
        {
            _certificate = TlsCertificate.CreateSelfSigned();
            _advertiser = new DnsSdAdvertiser();
        }
        catch (Exception ex)
        {
            viewModel.ShowError(ex.Message);
            return;
        }

        // Encryption is on at every start and never persisted.
        await RestartAsync(viewModel, encrypted: true);
    }

    // (Re)starts the listener and the DNS-SD record. The window keeps its switch disabled
    // meanwhile, so calls never overlap.
    private async Task RestartAsync(MainViewModel viewModel, bool encrypted)
    {
        _window!.CanToggleEncryption = false;
        try
        {
            if (_server is not null)
            {
                await _advertiser!.UnregisterAsync();
                await _server.DisposeAsync();
                _server = null;
            }

            _server = new ReceiverServer(_certificate!, encrypted: encrypted);
            _server.SessionStarted += _window.Attach;
            _server.Start();
            viewModel.EncryptionEnabled = encrypted;
            viewModel.ShowWaiting(_server.Port);

            await _advertiser!.RegisterAsync(_server.Port, encrypted);
        }
        catch (Exception ex)
        {
            viewModel.ShowError(ex.Message);
        }

        _window.CanToggleEncryption = true;
    }

    // Blocks briefly so the phone gets Bye and the DNS-SD record is withdrawn before the process ends.
    private void Shutdown()
    {
        var cleanup = Task.Run(async () =>
        {
            if (_advertiser is not null)
            {
                await _advertiser.DisposeAsync();
            }

            if (_server is not null)
            {
                await _server.DisposeAsync();
            }

            _certificate?.Dispose();
        });

        try
        {
            cleanup.Wait(ShutdownTimeout);
        }
        catch (AggregateException)
        {
            // Exiting anyway; the registration ends with the process.
        }
    }
}
