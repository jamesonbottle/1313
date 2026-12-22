using System.Diagnostics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using ScreenShare.Core.Input;
using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;

namespace ScreenShare.App.Input;

// Feeds mouse events on the player into TouchTracker and WheelAccumulator and sends the result to the
// phone. UI thread only. Idle until a session is attached and Enabled is true.
internal sealed class PointerCapture
{
    private readonly FrameworkElement _element;
    private readonly TouchTracker _touch;
    private readonly WheelAccumulator _wheel = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _trailingMove = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private ReceiverSession? _session;
    private int _videoWidth;
    private int _videoHeight;
    private bool _enabled;

    public PointerCapture(FrameworkElement element)
    {
        _element = element;
        _touch = new TouchTracker(Send);

        // Sends the last position of a drag that stopped inside the 16 ms window.
        _trailingMove.Tick += (_, _) =>
        {
            _touch.Flush(_clock.Elapsed);
            ScheduleTrailingMove();
        };

        // WinUI reports a second button's press and release as Moved, so one handler reads all three.
        // handledEventsToo: the player may mark its own pointer events handled.
        var pointer = new PointerEventHandler(OnPointer);
        element.AddHandler(UIElement.PointerPressedEvent, pointer, true);
        element.AddHandler(UIElement.PointerMovedEvent, pointer, true);
        element.AddHandler(UIElement.PointerReleasedEvent, pointer, true);
        element.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Release()), true);
        element.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnWheel), true);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (!value)
            {
                Release();
            }

            _enabled = value;
        }
    }

    public void Attach(ReceiverSession session, int videoWidth, int videoHeight)
    {
        _session = session;
        _videoWidth = videoWidth;
        _videoHeight = videoHeight;
    }

    // Call before the session is gone: finishes an open touch so no finger stays down on the phone.
    public void Detach()
    {
        Release();
        _session = null;
        _enabled = false;
    }

    private void Send(InputMessage message) => _session?.SendInput(message);

    private void Release()
    {
        _touch.Release();
        _wheel.Reset();
        _trailingMove.Stop();
    }

    private NormalizedPoint? Map(PointerPoint point, bool clamp) => PointerMapper.Map(
        point.Position.X, point.Position.Y, _element.ActualWidth, _element.ActualHeight, _videoWidth, _videoHeight, clamp);

    private void OnPointer(object sender, PointerRoutedEventArgs e)
    {
        if (!_enabled || _session is null)
        {
            return;
        }

        var current = e.GetCurrentPoint(_element);
        switch (current.Properties.PointerUpdateKind)
        {
            case PointerUpdateKind.RightButtonPressed:
                Send(new NavMessage(NavAction.Back));
                break;
            case PointerUpdateKind.MiddleButtonPressed:
                Send(new NavMessage(NavAction.Home));
                break;
            case PointerUpdateKind.XButton1Pressed:
                Send(new NavMessage(NavAction.Recents));
                break;
        }

        // A drag that leaves the video stays on its edge.
        if (Map(current, clamp: true) is not { } point)
        {
            return;
        }

        var inside = Map(current, clamp: false) is not null;

        // A release can go unseen (focus lost, Control off); a new press starts from a released button.
        if (current.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
        {
            _touch.Update(false, point, inside, _clock.Elapsed);
        }

        var wasDown = _touch.IsDown;
        _touch.Update(current.Properties.IsLeftButtonPressed, point, inside, _clock.Elapsed);
        if (!wasDown && _touch.IsDown)
        {
            _element.CapturePointer(e.Pointer); // so the release still arrives outside the player
        }
        else if (wasDown && !_touch.IsDown)
        {
            _element.ReleasePointerCapture(e.Pointer);
        }

        ScheduleTrailingMove();
    }

    private void ScheduleTrailingMove()
    {
        if (_touch.HasPendingMove)
        {
            _trailingMove.Start();
        }
        else
        {
            _trailingMove.Stop();
        }
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var current = e.GetCurrentPoint(_element);
        if (!_enabled || _session is null || Map(current, clamp: false) is not { } point)
        {
            return;
        }

        var delta = _wheel.Add(current.Properties.MouseWheelDelta);
        if (delta != 0)
        {
            Send(new ScrollMessage(point.X, point.Y, PointerMapper.WheelToDy(delta)));
        }
    }
}
