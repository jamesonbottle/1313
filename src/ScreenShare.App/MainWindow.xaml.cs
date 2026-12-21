using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScreenShare.App.Playback;
using ScreenShare.App.ViewModels;
using ScreenShare.App.Views;
using ScreenShare.Core.Net;

namespace ScreenShare.App;

public sealed partial class MainWindow : Window
{
    private Task _dialogClosed = Task.CompletedTask;
    private ReceiverSession? _playingSession;
    private StreamPlayer? _player;

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public MainViewModel ViewModel { get; }

    // Called on a thread-pool thread, right before the session runs.
    public void Attach(ReceiverSession session)
    {
        session.ConsentRequested += request => DispatcherQueue.TryEnqueue(() => _ = AskAsync(session, request));
        session.Ended += _ => DispatcherQueue.TryEnqueue(() =>
        {
            StopPlayback(session);
            ViewModel.ShowWaiting();
        });
    }

    private void StartPlayback(ReceiverSession session)
    {
        // The phone may have left already; its Ended has then run or is queued.
        if (session.Frames.Reader.Completion.IsCompleted || session.Hello is not { } hello)
        {
            return;
        }

        var player = new StreamPlayer(session.Frames, hello.Width, hello.Height, hello.Fps);
        player.Playing += () => DispatcherQueue.TryEnqueue(() => ShowBadge(player, "Playing"));
        player.Failed += message => DispatcherQueue.TryEnqueue(() =>
        {
            if (_player == player)
            {
                ViewModel.ShowError(message);
                ShowBadge(player, message);
                session.Stop();
            }
        });

        _player = player;
        _playingSession = session;
        Video.SetMediaPlayer(player.Player);
        Video.Visibility = Visibility.Visible;
        Info.Visibility = Visibility.Collapsed;
    }

    private void ShowBadge(StreamPlayer player, string text)
    {
        if (_player == player)
        {
            Badge.Text = text;
            Badge.Visibility = Visibility.Visible;
        }
    }

    private void StopPlayback(ReceiverSession session)
    {
        if (_playingSession != session)
        {
            return;
        }

        Video.SetMediaPlayer(null);
        Video.Visibility = Visibility.Collapsed;
        Badge.Visibility = Visibility.Collapsed;
        Info.Visibility = Visibility.Visible;
        _player?.Dispose();
        _player = null;
        _playingSession = null;
    }

    private async Task AskAsync(ReceiverSession session, ConsentRequest request)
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
            StartPlayback(session);
        }
        else
        {
            request.Deny();
        }
    }
}
