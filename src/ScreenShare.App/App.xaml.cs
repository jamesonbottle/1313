using Microsoft.UI.Xaml;
using ScreenShare.App.Discovery;
using ScreenShare.App.ViewModels;
using ScreenShare.Core.Net;

using Windows.Media.Core;

namespace ScreenShare.App;

public partial class App : Application
{
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);

    private TlsCertificate? _certificate;
    private ReceiverHost? _host;
    private MainWindow? _window;

    // Read on thread-pool threads when a session starts.
    private volatile bool _hevcDecoder;
    private volatile bool _hevcFailed;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!SingleInstance.TryClaim())
        {
            Exit();
            return;
        }

        var viewModel = new MainViewModel(DnsSdAdvertiser.InstanceName);
        _window = new MainWindow(viewModel, () => _hevcFailed = true);
        _window.Closed += (_, _) => Shutdown();
        _window.Activate();
        _ = FindHevcDecoderAsync(); // not awaited: listening must not wait for it

        try
        {
            _certificate = TlsCertificate.CreateSelfSigned();
            _host = new ReceiverHost(_certificate, new DnsSdAdvertiser());
            _host.SessionStarted += session =>
            {
                session.CanDecodeHevc = _hevcDecoder && !_hevcFailed;
                _window.Attach(session);
            };
            _host.Listen();
            viewModel.ShowWaiting(_host.Port);
            await _host.AdvertiseAsync();
        }
        catch (Exception ex)
        {
            viewModel.ShowError(ex.Message);
        }
    }

    // HEVC comes with an optional Windows codec pack. Unknown = none, and phones are asked for H.264.
    private async Task FindHevcDecoderAsync()
    {
        try
        {
            var found = await new CodecQuery().FindAllAsync(
                CodecKind.Video, CodecCategory.Decoder, CodecSubtypes.VideoFormatHevc);
            _hevcDecoder = found.Count > 0;
        }
        catch (Exception)
        {
            _hevcDecoder = false;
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
