namespace ScreenShare.Core.Protocol;

// A Hello of another protocol version: answered with Reject, not treated as a broken connection.
public sealed class ProtocolVersionException(int version)
    : Exception($"The phone speaks protocol {version}, this PC {HelloMessage.ProtoVersion}.");
