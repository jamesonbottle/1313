using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ScreenShare.App.Input;
using ScreenShare.App.Playback;
using ScreenShare.App.ViewModels;
using ScreenShare.App.Views;
using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;

namespace ScreenShare.App;

public sealed partial class MainWindow : Window
{
    private Task _dialogClosed = Task.CompletedTask;
    private ReceiverSession? _playingSession;
    private VideoPlayback? _playback;
    private readonly PointerCapture _capture;
    private DispatcherTimer? _statsTimer;
    private int _shownPort;
    private readonly Fullscreen _fullscreen;

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _capture = new PointerCapture(Video);
        _fullscreen = new Fullscreen(AppWindow);
    }

    public MainViewModel ViewModel { get; }

    // The user flipped the encryption switch; App passes it to ReceiverHost.
    public event Action<bool>? EncryptionChanged;

    // Makes the switch, the badge and the port follow the listener. Any thread.
    public void ShowListener(ReceiverHost host) => DispatcherQueue.TryEnqueue(() =>
    {
        ViewModel.EncryptionEnabled = host.Encrypted;
        if (host.Port != _shownPort)
        {
            _shownPort = host.Port;
            if (_shownPort != 0)
            {
                ViewModel.ShowWaiting(_shownPort);
            }
        }

        // Raises Toggled when it changes the value; the host ignores the mode it already has.
        if (!host.Switching)
        {
            EncryptionSwitch.IsOn = host.Encrypted;
        }

        EncryptionSwitch.IsEnabled = host.CanSwitch;
    });

    private void OnEncryptionToggled(object sender, RoutedEventArgs e) =>
        EncryptionChanged?.Invoke(((ToggleSwitch)sender).IsOn);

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

        _playingSession = session;
        Video.Visibility = Visibility.Visible;
        StopButton.Visibility = Visibility.Visible;

        // Control is off at every session start and offered only when the phone allowed it.
        ControlSwitch.IsOn = false;
        ControlSwitch.Visibility = hello.Input ? Visibility.Visible : Visibility.Collapsed;
        _capture.Attach(session, hello.Width, hello.Height);
        var playback = new VideoPlayback(Video, session, hello);
        playback.Playing += () => ShowBadge("Playing");
        playback.Recovering += () => ShowBadge("Recovering");
        playback.GaveUp += message =>
        {
            ViewModel.ShowError(message);
            ShowBadge(message);
            EndSession(session);
        };
        _playback = playback;
        playback.Start();
        StartStats(session, playback);
        Info.Visibility = Visibility.Collapsed;
    }

    // Detach first: the pointer Up it queues must go out before Bye.
    private void EndSession(ReceiverSession session)
    {
        _capture.Detach();
        session.Stop();
    }

    // Once a second: frames in from the phone, frames played, frames dropped, keyframe requests, bitrate.
    private void StartStats(ReceiverSession session, VideoPlayback playback)
    {
        long received = 0, played = 0, bytes = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            var frames = session.Frames;
            var total = playback.Played;
            Stats.Text = $"in {frames.Received - received} fps · played {total - played} fps · " +
                $"{(frames.Bytes - bytes) * 8 / 1_000_000.0:0.0} Mbit/s · dropped {frames.Discarded} · key requests {frames.KeyframeRequests}";
            received = frames.Received;
            played = total;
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

    private void OnFullscreenKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        _fullscreen.Toggle();
        args.Handled = true;
    }

    private void OnEscapeKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) =>
        args.Handled = _fullscreen.Exit();

    // Ignored while Control is on: the double click is also two taps on the phone.
    private void OnVideoDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!ControlSwitch.IsOn)
        {
            _fullscreen.Toggle();
        }
    }

    private void OnControlToggled(object sender, RoutedEventArgs e) => _capture.Enabled = ControlSwitch.IsOn;

    // Stop sends Bye; Ended then returns the window to waiting.
    private void OnStopClick(object sender, RoutedEventArgs e)
    {
        if (_playingSession is { } session)
        {
            EndSession(session);
        }
    }

    private void ShowBadge(string text)
    {
        Badge.Text = text;
        Badge.Visibility = Visibility.Visible;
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
        _playback?.Dispose();
        _playback = null;
        Video.Visibility = Visibility.Collapsed;
        Badge.Visibility = Visibility.Collapsed;
        StopButton.Visibility = Visibility.Collapsed;
        _fullscreen.Exit();
        Info.Visibility = Visibility.Visible;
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
