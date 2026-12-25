using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace ScreenShare.App.ViewModels;

// Text shown by MainWindow. Change it on the UI thread only.
public sealed partial class MainViewModel(string pcName) : ObservableObject
{
    private string _status = "Starting…";
    private string _address = "";
    private string _problem = "";
    private int _port;

    private bool _unencrypted;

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

    // Why the last phone could not stream; empty when there is nothing to say.
    public string Problem
    {
        get => _problem;
        private set => SetProperty(ref _problem, value);
    }

    public void ShowWaiting(int port)
    {
        _port = port;
        Address = $"Port {port}";
        ShowWaiting();
    }

    public void ShowWaiting() => Status = _port == 0 ? "Not listening" : "Waiting for a phone";

    public void ShowConsent(string phoneName)
    {
        Problem = "";
        Status = $"{phoneName} wants to connect";
    }

    public void ShowConnected(string phoneName) => Status = $"Connected to {phoneName}. Waiting for video…";

    // The app itself cannot work: replaces the status.
    public void ShowError(string message) => Status = message;

    // One session went wrong: stays beside the status until the next phone asks.
    public void ShowProblem(string message) => Problem = message;
}
