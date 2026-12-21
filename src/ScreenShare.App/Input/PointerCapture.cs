using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using ScreenShare.Core.Input;
using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;

namespace ScreenShare.App.Input;

// Turns mouse events on the player into control frames for the phone. UI thread only.
// Idle until a session is attached and Enabled is true.
internal sealed class PointerCapture
{
    private static readonly long MoveIntervalTicks = TimeSpan.FromMilliseconds(16).Ticks;

    private readonly FrameworkElement _element;
    private ReceiverSession? _session;
    private int _videoWidth;
    private int _videoHeight;
    private bool _enabled;
    private bool _down;
    private NormalizedPoint _last;
    private long _lastMoveTicks;

    public PointerCapture(FrameworkElement element)
    {
        _element = element;

        // handledEventsToo: the player may mark its own pointer events handled.
        element.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        element.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        element.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        element.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnCaptureLost), true);
        element.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnWheel), true);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (!value)
            {
                ReleaseIfDown();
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
        ReleaseIfDown();
        _session = null;
        _enabled = false;
    }

    private NormalizedPoint? Map(PointerRoutedEventArgs e)
    {
        var position = e.GetCurrentPoint(_element).Position;
        return PointerMapper.Map(position.X, position.Y, _element.ActualWidth, _element.ActualHeight, _videoWidth, _videoHeight);
    }

    private void Send(InputMessage message) => _session?.SendInput(message);

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_enabled || _session is null)
        {
            return;
        }

        switch (e.GetCurrentPoint(_element).Properties.PointerUpdateKind)
        {
            case PointerUpdateKind.LeftButtonPressed:
                if (!_down && Map(e) is { } point)
                {
                    _element.CapturePointer(e.Pointer); // so Up still arrives outside the player
                    _down = true;
                    _last = point;
                    _lastMoveTicks = Environment.TickCount64 * TimeSpan.TicksPerMillisecond;
                    Send(new PointerMessage(PointerAction.Down, point.X, point.Y));
                }

                break;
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
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_down || Map(e) is not { } point)
        {
            return;
        }

        // At most one Move per 16 ms; the latest position wins at the next sample.
        var now = Environment.TickCount64 * TimeSpan.TicksPerMillisecond;
        if (now - _lastMoveTicks < MoveIntervalTicks)
        {
            return;
        }

        _lastMoveTicks = now;
        _last = point;
        Send(new PointerMessage(PointerAction.Move, point.X, point.Y));
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_down || e.GetCurrentPoint(_element).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
        {
            return;
        }

        _element.ReleasePointerCapture(e.Pointer);
        ReleaseIfDown(Map(e) ?? _last);
    }

    // The pointer capture ends for any reason (window deactivated, element removed).
    private void OnCaptureLost(object sender, PointerRoutedEventArgs e) => ReleaseIfDown();

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        if (!_enabled || _session is null || Map(e) is not { } point)
        {
            return;
        }

        var dy = PointerMapper.WheelToDy(e.GetCurrentPoint(_element).Properties.MouseWheelDelta);
        if (dy != 0)
        {
            Send(new ScrollMessage(point.X, point.Y, dy));
        }
    }

    private void ReleaseIfDown(NormalizedPoint? at = null)
    {
        if (!_down)
        {
            return;
        }

        _down = false;
        var point = at ?? _last;
        Send(new PointerMessage(PointerAction.Up, point.X, point.Y));
    }
}
