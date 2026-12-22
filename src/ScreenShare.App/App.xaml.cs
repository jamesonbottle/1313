using Microsoft.UI.Xaml;
using ScreenShare.App.Discovery;
using ScreenShare.App.ViewModels;
using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;

namespace ScreenShare.App;

public partial class App : Application
{
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);

    private TlsCertificate? _certificate;
    private ReceiverHost? _host;
    private MainWindow? _window;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!SingleInstance.TryClaim())
        {
            Exit();
            return;
        }

        var viewModel = new MainViewModel(DnsSdAdvertiser.InstanceName);
        _window = new MainWindow(viewModel);
        _window.Closed += (_, _) => Shutdown();
        _window.Activate();

        try
        {
            await _window.CheckDecoderAsync(VideoCodec.H265);
            _certificate = TlsCertificate.CreateSelfSigned();
            _host = new ReceiverHost(_certificate, new DnsSdAdvertiser());
            _host.SessionStarted += _window.Attach;
            _host.Listen();
            viewModel.ShowWaiting(_host.Port);
            await _host.AdvertiseAsync();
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
            if (_host is not null)
            {
                await _host.DisposeAsync();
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
