namespace ScreenShare.Core.Protocol;

public readonly record struct Frame(FrameType Type, byte[] Payload);
