namespace ScreenShare.Core.Stats;

// Cumulative counters of one session at one moment. At is any monotonic clock.
// Width and Height are the decoded picture, 0 until the player knows them.
// Lag is that of the last rendered frame, null if the player never reported one.
public sealed record StatsSample(
    TimeSpan At,
    long Received,
    long Bytes,
    long Fed,
    long Rendered,
    long Dropped,
    long DropKeyRequests,
    long DecodeErrors,
    long Restarts,
    int QueueDepth,
    int QueueCapacity,
    int Width,
    int Height,
    TimeSpan? Lag);
