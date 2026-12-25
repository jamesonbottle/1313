using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Net;

// How a session ended.
public abstract record SessionEnd
{
    private SessionEnd()
    {
    }

    // Bye, a closed connection, Deny, Stop or shutdown: nothing to explain.
    public sealed record Closed : SessionEnd;

    // Hello asked for something this PC cannot do, so no consent was asked.
    // Hello is null for another protocol version.
    public sealed record Refused(RejectReason Reason, HelloMessage? Hello) : SessionEnd;

    // The phone said its screen capture failed.
    public sealed record CaptureFailed : SessionEnd;

    // A protocol or network error.
    public sealed record Broken(Exception Error) : SessionEnd;
}
