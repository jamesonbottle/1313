namespace ScreenShare.Core.Protocol;

// The payload byte of Bye. The PC sends Normal or DecoderFailed, the phone Normal or CaptureFailed.
public enum ByeReason : byte
{
    Normal = 0,
    DecoderFailed = 1,
    CaptureFailed = 2,
}
