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
        _window.Closed += (_, _) => Shutdown();
        _window.Activate();

        try
        {
            _certificate = TlsCertificate.CreateSelfSigned();
            _server = new ReceiverServer(_certificate);
            _server.SessionStarted += _window.Attach;
            _server.Start();
            viewModel.ShowWaiting(_server.Port);

            _advertiser = new DnsSdAdvertiser();
            await _advertiser.RegisterAsync(_server.Port, encrypted: true);
        }
        catch (Exception ex)
        {
            viewModel.ShowError(ex.Message);
        }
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
