using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class InputMessageTests
{
    [Fact]
    public void Pointer_Payload_IsActionThenBigEndianXY()
    {
        var message = new PointerMessage(PointerAction.Move, 0x1234, 0xABCD);

        Assert.Equal(FrameType.Pointer, message.Type);
        Assert.Equal(new byte[] { 1, 0x12, 0x34, 0xAB, 0xCD }, message.ToPayload());
    }

    [Theory]
    [InlineData(PointerAction.Down, 0)]
    [InlineData(PointerAction.Move, 1)]
    [InlineData(PointerAction.Up, 2)]
    public void Pointer_ActionBytes_MatchSpec(PointerAction action, byte expected) =>
        Assert.Equal(expected, new PointerMessage(action, 0, 0).ToPayload()[0]);

    [Fact]
    public void Pointer_ExtremeCoordinates()
    {
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0 }, new PointerMessage(PointerAction.Down, 0, 0).ToPayload());
        Assert.Equal(
            new byte[] { 2, 0xFF, 0xFF, 0xFF, 0xFF },
            new PointerMessage(PointerAction.Up, ushort.MaxValue, ushort.MaxValue).ToPayload());
    }

    [Fact]
    public void Scroll_Payload_IsXYThenSignedDy()
    {
        var message = new ScrollMessage(0x0102, 0x0304, 0x0506);

        Assert.Equal(FrameType.Scroll, message.Type);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, message.ToPayload());
    }

    [Fact]
    public void Scroll_NegativeDy_IsTwosComplement() =>
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0xFF, 0xFE }, new ScrollMessage(0, 0, -2).ToPayload());

    [Theory]
    [InlineData(NavAction.Back, 0)]
    [InlineData(NavAction.Home, 1)]
    [InlineData(NavAction.Recents, 2)]
    public void Nav_Payload_IsOneByte(NavAction action, byte expected)
    {
        var message = new NavMessage(action);

        Assert.Equal(FrameType.Nav, message.Type);
        Assert.Equal(new[] { expected }, message.ToPayload());
    }
}
