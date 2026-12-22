using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ScreenShare.App.Input;
using ScreenShare.App.Playback;
using ScreenShare.App.ViewModels;
using ScreenShare.App.Views;
using ScreenShare.Core.Display;
using ScreenShare.Core.Net;
using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;

namespace ScreenShare.App;

public sealed partial class MainWindow : Window
{
    private Task _dialogClosed = Task.CompletedTask;
    private ContentDialog? _notice;
    private ReceiverSession? _playingSession;
    private VideoPlayback? _playback;
    private readonly PointerCapture _capture;
    private readonly StatsPanel _stats;
    private readonly VideoWindow _videoWindow;

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _capture = new PointerCapture(Video);
        _stats = new StatsPanel(Stats);
        _videoWindow = new VideoWindow(this);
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

        _playingSession = session;
        ViewModel.Unencrypted = !session.Encrypted;
        Video.Visibility = Visibility.Visible;
        StopButton.Visibility = Visibility.Visible;
        RecordButton.Visibility = Visibility.Visible;

        // Control is off at every session start and offered only when the phone allowed it.
        ControlSwitch.IsOn = false;
        ControlSwitch.Visibility = hello.Input ? Visibility.Visible : Visibility.Collapsed;
        var video = new VideoShape(hello.Width, hello.Height);
        _capture.Attach(session, video);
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
        _stats.Start(session.Frames, session.Audio, hello.Audio, hello.Video, playback);
        _videoWindow.Show(video);
        Info.Visibility = Visibility.Collapsed;
        Decoder.Visibility = Visibility.Collapsed;
    }

    // Detach first: the pointer Up it queues must go out before Bye.
    private void EndSession(ReceiverSession session)
    {
        _capture.Detach();
        session.Stop();
    }

    private void OnFullscreenKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        _videoWindow.ToggleFullScreen();
        args.Handled = true;
    }

    private void OnEscapeKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) =>
        args.Handled = _videoWindow.ExitFullScreen();

    // Ignored while Control is on: the double click is also two taps on the phone.
    private void OnVideoDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!ControlSwitch.IsOn)
        {
            _videoWindow.ToggleFullScreen();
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

    // Saves the next 15 s of what the phone sends to Downloads (video + .csv) for inspection with ffmpeg.
    private async void OnRecordClick(object sender, RoutedEventArgs e)
    {
        if (_playingSession is not { Hello: { } hello } session)
        {
            return;
        }

        var name = $"screenshare-clip-{DateTime.Now:HHmmss}";
        ClipRecorder recorder;
        try
        {
            recorder = new ClipRecorder(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", name),
                hello.Video);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowBadge($"Cannot record: {ex.Message}");
            return;
        }

        RecordButton.IsEnabled = false;
        ShowBadge("Recording 15 s");
        var frames = session.Frames;
        frames.Tap = recorder.Write;
        await Task.Delay(TimeSpan.FromSeconds(15));
        frames.Tap = null;
        recorder.Dispose();
        RecordButton.IsEnabled = true;
        ShowBadge($"Saved {name} to Downloads");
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

        ViewModel.Unencrypted = false;
        _stats.Stop();
        _capture.Detach();
        ControlSwitch.IsOn = false;
        ControlSwitch.Visibility = Visibility.Collapsed;
        _playback?.Dispose();
        _playback = null;
        Video.Visibility = Visibility.Collapsed;
        Badge.Visibility = Visibility.Collapsed;
        StopButton.Visibility = Visibility.Collapsed;
        RecordButton.Visibility = Visibility.Collapsed;
        _videoWindow.Hide();
        Info.Visibility = Visibility.Visible;
        Decoder.Visibility = Visibility.Visible;
        _playingSession = null;
    }

    private async Task AskAsync(ReceiverSession session, ConsentRequest request)
    {
        // A notice about an earlier phone must not hold this request back.
        _notice?.Hide();

        if (session.Hello is { Video: VideoCodec.H265 })
        {
            // Asked again: the extension may have been installed since the app started.
            var installed = await HevcDecoder.IsInstalledAsync();
            ViewModel.ShowHevc(installed);
            if (!installed)
            {
                request.Deny();
                await ShowNoHevcAsync(request.PhoneName);
                return;
            }
        }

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

    private async Task ShowNoHevcAsync(string phoneName)
    {
        await _dialogClosed;
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "H.265 is not available on this PC",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = $"{phoneName} wants to send H.265 video, but Windows has no HEVC decoder. " +
                    "Install HEVC Video Extensions from the Microsoft Store, or choose H.264 on the phone.",
            },
            CloseButtonText = "OK",
        };
        _notice = dialog;
        var shown = dialog.ShowAsync().AsTask();
        _dialogClosed = shown;
        await shown;
        _notice = null;
    }
}
