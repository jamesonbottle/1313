namespace ScreenShare.Core.Input;

// Collects wheel deltas into whole notches. Touchpads report small fractions, and a swipe that short
// is a tap on the phone.
public sealed class WheelAccumulator
{
    private const int Notch = 120;
    private int _rest;

    // Returns the delta to scroll now: a multiple of 120, possibly 0.
    public int Add(int delta)
    {
        if (Math.Sign(delta) != Math.Sign(_rest))
        {
            _rest = 0;
        }

        _rest += delta;
        var whole = _rest / Notch * Notch;
        _rest -= whole;
        return whole;
    }

    public void Reset() => _rest = 0;
}
