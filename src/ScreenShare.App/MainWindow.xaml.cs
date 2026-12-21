using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScreenShare.App.ViewModels;
using ScreenShare.App.Views;
using ScreenShare.Core.Net;

namespace ScreenShare.App;

public sealed partial class MainWindow : Window
{
    private Task _dialogClosed = Task.CompletedTask;

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public MainViewModel ViewModel { get; }

    // Called on a thread-pool thread, right before the session runs.
    public void Attach(ReceiverSession session)
    {
        session.ConsentRequested += request => DispatcherQueue.TryEnqueue(() => _ = AskAsync(request));
        session.Ended += _ => DispatcherQueue.TryEnqueue(ViewModel.ShowWaiting);
    }

    private async Task AskAsync(ConsentRequest request)
    {
        // WinUI allows one open ContentDialog; let the previous one finish closing.
        await _dialogClosed;
        if (request.Decision.IsCompleted)
        {
            return;
        }

        ViewModel.ShowConsent(request.PhoneName);
        var dialog = new ConsentDialog(request) { XamlRoot = Root.XamlRoot };
        var shown = dialog.ShowAsync().AsTask();
        _dialogClosed = shown;

        // The phone left while the dialog was open.
        _ = request.Decision.ContinueWith(
            _ => DispatcherQueue.TryEnqueue(dialog.Hide),
            TaskContinuationOptions.OnlyOnCanceled);

        var result = await shown;
        if (request.Decision.IsCanceled)
        {
            return;
        }

        if (result == ContentDialogResult.Primary)
        {
            request.Allow();
            ViewModel.ShowConnected(request.PhoneName);
        }
        else
        {
            request.Deny();
        }
    }
}
