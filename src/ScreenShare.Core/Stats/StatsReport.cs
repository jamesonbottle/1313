using System.Globalization;

using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Stats;

// The text of the stats panel: rates between two samples, totals from the newer one.
public static class StatsReport
{
    public static string Format(StatsSample before, StatsSample now)
    {
        var seconds = (now.At - before.At).TotalSeconds;
        double Rate(long from, long to) => seconds > 0 ? (to - from) / seconds : 0;

        var size = now.Width > 0 && now.Height > 0 ? $"{now.Width}x{now.Height}" : "size unknown";

        // Frames can be fed and played while the player stays silent about rendering them.
        var rendered = now.Lag is null
            ? "shown not reported"
            : string.Create(CultureInfo.InvariantCulture, $"shown {Rate(before.Rendered, now.Rendered):0} fps");
        var lag = now.Lag is { } value
            ? string.Create(CultureInfo.InvariantCulture, $"{value.TotalMilliseconds:0} ms")
            : "not reported";

        var text = string.Join('\n',
            $"{(now.Codec == VideoCodec.Hevc ? "HEVC" : "H.264")} {size} · decoder not reported by Media Foundation",
            string.Create(CultureInfo.InvariantCulture,
                $"in {Rate(before.Received, now.Received):0} fps · to decoder {Rate(before.Fed, now.Fed):0} fps · {rendered}"),
            string.Create(CultureInfo.InvariantCulture,
                $"{Rate(before.Bytes, now.Bytes) * 8 / 1_000_000:0.0} Mbit/s · queue {now.QueueDepth}/{now.QueueCapacity} · dropped {now.Dropped}"),
            $"key requests {now.DropKeyRequests + now.Restarts} · decode errors {now.DecodeErrors} · restarts {now.Restarts}",
            $"render lag {lag} · end-to-end latency not measurable");

        return now.AudioBitrate is { } bitrate
            ? string.Create(CultureInfo.InvariantCulture,
                $"{text}\n{now.AudioName} {bitrate / 1000} kbit/s · audio in {Rate(before.AudioReceived, now.AudioReceived):0} frames/s")
            : text;
    }
}
