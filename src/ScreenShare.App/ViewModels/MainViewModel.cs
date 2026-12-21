using CommunityToolkit.Mvvm.ComponentModel;

namespace ScreenShare.App.ViewModels;

// Text shown by MainWindow. Change it on the UI thread only.
public sealed partial class MainViewModel(string pcName) : ObservableObject
{
    private string _status = "Starting…";
    private string _address = "";
    private int _port;

    public string PcName { get; } = pcName;

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    // Port for the phone's manual entry, used when discovery does not work on a network.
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

    public void ShowConnected(string phoneName) => Status = $"Connected to {phoneName}. Video playback is not built yet.";

    public void ShowError(string message) => Status = message;
}
