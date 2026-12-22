using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Input;

// Turns "is the left button held, and where" into Pointer frames. Driven by button state, not by
// press and release events, so chorded buttons cannot leave a finger down. Not thread-safe.
public sealed class TouchTracker(Action<InputMessage> send)
{
    private static readonly TimeSpan MoveInterval = TimeSpan.FromMilliseconds(16);

    private bool _pressed;
    private NormalizedPoint _point;
    private NormalizedPoint _sent;
    private TimeSpan _sentAt;

    public bool IsDown { get; private set; }

    // A position newer than the last frame is waiting for Flush.
    public bool HasPendingMove => IsDown && _point != _sent;

    // point is clamped to the video; inside = the mouse really is on it. A touch starts only there.
    // now = any monotonic clock.
    public void Update(bool pressed, NormalizedPoint point, bool inside, TimeSpan now)
    {
        var started = pressed && !_pressed;
        _pressed = pressed;

        if (IsDown)
        {
            _point = point;
            if (pressed)
            {
                Flush(now);
            }
            else
            {
                Release();
            }
        }
        else if (started && inside)
        {
            IsDown = true;
            _point = point;
            Send(PointerAction.Down, now);
        }
    }

    // Sends the latest position, at most once per 16 ms.
    public void Flush(TimeSpan now)
    {
        if (HasPendingMove && now - _sentAt >= MoveInterval)
        {
            Send(PointerAction.Move, now);
        }
    }

    // Lifts the finger at the latest position. No-op when it is not down.
    public void Release()
    {
        if (IsDown)
        {
            IsDown = false;
            Send(PointerAction.Up, _sentAt);
        }
    }

    private void Send(PointerAction action, TimeSpan now)
    {
        _sent = _point;
        _sentAt = now;
        send(new PointerMessage(action, _point.X, _point.Y));
    }
}
