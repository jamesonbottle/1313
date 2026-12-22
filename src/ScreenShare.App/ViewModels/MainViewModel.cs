using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace ScreenShare.App.ViewModels;

// Text shown by MainWindow. Change it on the UI thread only.
public sealed partial class MainViewModel(string pcName) : ObservableObject
{
    private string _status = "Starting…";
    private string _address = "";
    private int _port;

    private bool _unencrypted;
    private string _hevcDecoder = "";

    public string PcName { get; } = pcName;

    // True while the running session is plaintext (the phone's choice).
    public bool Unencrypted
    {
        get => _unencrypted;
        set
        {
            if (SetProperty(ref _unencrypted, value))
            {
                OnPropertyChanged(nameof(UnencryptedVisibility));
            }
        }
    }

    public Visibility UnencryptedVisibility => _unencrypted ? Visibility.Visible : Visibility.Collapsed;

    // Empty until the codecs have been listed.
    public string HevcDecoder
    {
        get => _hevcDecoder;
        private set => SetProperty(ref _hevcDecoder, value);
    }

    public void ShowHevcDecoder(bool present) =>
        HevcDecoder = present ? "H.265 (HEVC) decoder: available" : "H.265 (HEVC) decoder: not installed";

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    // The listening port, for firewall checks and the CI smoke test.
    public string Address
    {
        get => _address;
        private set => SetProperty(ref _address, value);
    }

    public void ShowWaiting(int port)
    {
        _port = port;
        Address = $"Port {port}";
        ShowWaiting();
    }

    public void ShowWaiting() => Status = _port == 0 ? "Not listening" : "Waiting for a phone";

    public void ShowConsent(string phoneName) => Status = $"{phoneName} wants to connect";

    public void ShowConnected(string phoneName) => Status = $"Connected to {phoneName}. Waiting for video…";

    public void ShowError(string message) => Status = message;
}
