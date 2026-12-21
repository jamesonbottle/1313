using System.Buffers.Binary;

namespace ScreenShare.Core.Protocol;

public enum PointerAction : byte
{
    Down = 0,
    Move = 1,
    Up = 2,
}

public enum NavAction : byte
{
    Back = 0,
    Home = 1,
    Recents = 2,
}

// PC → phone control frames (PROTOCOL.md 07-09). Coordinates are u16 over the video frame.
public abstract record InputMessage
{
    public abstract FrameType Type { get; }

    public abstract byte[] ToPayload();
}

public sealed record PointerMessage(PointerAction Action, ushort X, ushort Y) : InputMessage
{
    public override FrameType Type => FrameType.Pointer;

    public override byte[] ToPayload()
    {
        var payload = new byte[5];
        payload[0] = (byte)Action;
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(1), X);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(3), Y);
        return payload;
    }
}

public sealed record ScrollMessage(ushort X, ushort Y, short Dy) : InputMessage
{
    public override FrameType Type => FrameType.Scroll;

    public override byte[] ToPayload()
    {
        var payload = new byte[6];
        BinaryPrimitives.WriteUInt16BigEndian(payload, X);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(2), Y);
        BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(4), Dy);
        return payload;
    }
}

public sealed record NavMessage(NavAction Action) : InputMessage
{
    public override FrameType Type => FrameType.Nav;

    public override byte[] ToPayload() => [(byte)Action];
}
