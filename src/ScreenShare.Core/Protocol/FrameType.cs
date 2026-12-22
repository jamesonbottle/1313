namespace ScreenShare.Core.Protocol;

public enum FrameType : byte
{
    Hello = 0x01,
    Accept = 0x02,
    Reject = 0x03,
    Video = 0x04,
    RequestKeyframe = 0x05,
    Bye = 0x06,
    Pointer = 0x07,
    Scroll = 0x08,
    Nav = 0x09,
    Audio = 0x10,
}
