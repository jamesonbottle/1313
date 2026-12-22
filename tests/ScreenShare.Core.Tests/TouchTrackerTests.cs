using ScreenShare.Core.Input;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class TouchTrackerTests
{
    private static readonly NormalizedPoint A = new(1, 1);
    private static readonly NormalizedPoint B = new(2, 2);

    private readonly List<PointerMessage> _sent = [];
    private readonly TouchTracker _touch;

    public TouchTrackerTests() => _touch = new TouchTracker(m => _sent.Add((PointerMessage)m));

    private static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);

    [Fact]
    public void PressAndRelease_SendDownAndUp()
    {
        _touch.Update(true, A, inside: true, Ms(100));
        _touch.Update(false, B, inside: true, Ms(101));

        Assert.Equal(2, _sent.Count);
        Assert.Equal(new PointerMessage(PointerAction.Down, 1, 1), _sent[0]);
        Assert.Equal(new PointerMessage(PointerAction.Up, 2, 2), _sent[1]);
    }

    [Fact]
    public void APressThatStartsOffTheVideo_SendsNothing_EvenAfterDraggingOn()
    {
        _touch.Update(true, A, inside: false, Ms(100));
        _touch.Update(true, B, inside: true, Ms(200));
        _touch.Update(false, B, inside: true, Ms(300));

        Assert.Empty(_sent);
    }

    [Fact]
    public void AMoveInsideTheInterval_IsHeld_ThenFlushed()
    {
        _touch.Update(true, A, inside: true, Ms(100));
        _touch.Update(true, B, inside: true, Ms(105));
        Assert.Single(_sent);
        Assert.True(_touch.HasPendingMove);

        _touch.Flush(Ms(116));

        Assert.Equal(new PointerMessage(PointerAction.Move, 2, 2), _sent[^1]);
        Assert.False(_touch.HasPendingMove);
    }

    [Fact]
    public void Release_SendsUpOnce()
    {
        _touch.Update(true, A, inside: true, Ms(100));
        _touch.Release();
        _touch.Release();
        _touch.Update(true, B, inside: true, Ms(200)); // button still held: no new touch

        Assert.Equal(2, _sent.Count);
    }
}
