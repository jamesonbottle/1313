using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Stats;

// Cumulative counters of one session at one moment. At is any monotonic clock.
// Width and Height are the decoded picture, 0 until the player knows them.
// AudioBitrate is the announced one, null without audio.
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
    TimeSpan? Lag,
    int? AudioBitrate = null,
    long AudioReceived = 0,
    string AudioName = "AAC",
    VideoCodec Codec = VideoCodec.H264);
