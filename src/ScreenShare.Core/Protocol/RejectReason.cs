namespace ScreenShare.Core.Protocol;

// The payload byte of Reject.
public enum RejectReason : byte
{
    Denied = 1,
    Busy = 2,
    ProtocolVersion = 3,
    NoH265Decoder = 4,
    SizeNotDecodable = 5,
}
