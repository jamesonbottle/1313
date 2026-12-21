using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ScreenShare.App.Input;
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
    private readonly PointerCapture _capture;
    private DispatcherTimer? _statsTimer;

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _capture = new PointerCapture(Video);
    }

    public MainViewModel ViewModel { get; }

    // The user flipped the encryption switch; App restarts the listener.
    public event Action<bool>? EncryptionChanged;

    public bool CanToggleEncryption { set => EncryptionSwitch.IsEnabled = value; }

    private void OnEncryptionToggled(object sender, RoutedEventArgs e) =>
        EncryptionChanged?.Invoke(((ToggleSwitch)sender).IsOn);

    // Called on a thread-pool thread, right before the session runs.
    public void Attach(ReceiverSession session)
    {
        // No switching while a session runs.
        DispatcherQueue.TryEnqueue(() => CanToggleEncryption = false);
        session.ConsentRequested += request => DispatcherQueue.TryEnqueue(() => _ = AskAsync(session, request));
        session.Ended += _ => DispatcherQueue.TryEnqueue(() =>
        {
            StopPlayback(session);
            ViewModel.ShowWaiting();
            CanToggleEncryption = true;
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
        StopButton.Visibility = Visibility.Visible;

        // Control is off at every session start and offered only when the phone allowed it.
        ControlSwitch.IsOn = false;
        ControlSwitch.Visibility = hello.Input ? Visibility.Visible : Visibility.Collapsed;
        _capture.Attach(session, hello.Width, hello.Height);
        StartStats(session, player);
        Info.Visibility = Visibility.Collapsed;
    }

    // Once a second: frames in from the phone, frames played, frames dropped, keyframe requests, bitrate.
    private void StartStats(ReceiverSession session, StreamPlayer player)
    {
        long received = 0, pulled = 0, bytes = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            var frames = session.Frames;
            Stats.Text = $"in {frames.Received - received} fps · played {player.Pulled - pulled} fps · " +
                $"{(frames.Bytes - bytes) * 8 / 1_000_000.0:0.0} Mbit/s · dropped {frames.Discarded} · key requests {frames.KeyframeRequests}";
            received = frames.Received;
            pulled = player.Pulled;
            bytes = frames.Bytes;
        };
        Stats.Visibility = Visibility.Visible;
        _statsTimer = timer;
        timer.Start();
    }

    private void StopStats()
    {
        _statsTimer?.Stop();
        _statsTimer = null;
        Stats.Visibility = Visibility.Collapsed;
    }

    private void SetFullscreen(bool on) =>
        AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);

    private void ToggleFullscreen() =>
        SetFullscreen(AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen);

    private void OnFullscreenKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ToggleFullscreen();
        args.Handled = true;
    }

    private void OnEscapeKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            SetFullscreen(false);
            args.Handled = true;
        }
    }

    // Ignored while Control is on: the double click is also two taps on the phone.
    private void OnVideoDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!ControlSwitch.IsOn)
        {
            ToggleFullscreen();
        }
    }

    private void OnControlToggled(object sender, RoutedEventArgs e) => _capture.Enabled = ControlSwitch.IsOn;

    // Stop sends Bye; Ended then returns the window to waiting.
    private void OnStopClick(object sender, RoutedEventArgs e) => _playingSession?.Stop();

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

        StopStats();
        _capture.Detach();
        ControlSwitch.IsOn = false;
        ControlSwitch.Visibility = Visibility.Collapsed;
        Video.SetMediaPlayer(null);
        Video.Visibility = Visibility.Collapsed;
        Badge.Visibility = Visibility.Collapsed;
        StopButton.Visibility = Visibility.Collapsed;
        SetFullscreen(false);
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
