using ScreenShare.Core.Protocol;
using ScreenShare.Core.Stats;
using ScreenShare.Core.Video;
using Xunit;

namespace ScreenShare.Core.Tests;

public sealed class StatsReportTests
{
    private static readonly StatsSample Start =
        new(VideoCodec.H264, TimeSpan.Zero, 0, 0, 0, 0, 0, 0, 0, 0, 0, 16, 0, 0, null, null, 0);

    private static readonly StatsSample Later = new(
        VideoCodec.H264, TimeSpan.FromSeconds(2), 60, 1_000_000, 58, 56, 2, 1, 3, 2, 4, 16, 288, 640,
        TimeSpan.FromMilliseconds(12), null, 0);

    [Fact]
    public void RatesAreOverTheElapsedTimeAndTotalsAreTheNewest()
    {
        Assert.Equal(
            "H.264 288x640 · decoder not reported by Media Foundation\n" +
            "in 30 fps · to decoder 29 fps · shown 28 fps\n" +
            "4.0 Mbit/s · queue 4/16 · dropped 2\n" +
            "key requests 3 · decode errors 3 · restarts 2\n" +
            "render lag 12 ms · end-to-end latency not measurable",
            StatsReport.Format(Start, Later));
    }

    [Fact]
    public void TheCodecAndTheAudioOfTheSessionAreNamed()
    {
        var now = Later with
        {
            Codec = VideoCodec.H265,
            Audio = new AudioFormat(48000, 2, 128000, AudioCodec.Opus),
            AudioReceived = 100,
        };

        var text = StatsReport.Format(Start, now);

        Assert.StartsWith("H.265 288x640", text);
        Assert.EndsWith("\nOpus 128 kbit/s · audio in 50 frames/s", text);
    }

    [Fact]
    public void WhatThePlayerDoesNotReportIsSaidSo()
    {
        var text = StatsReport.Format(Start, Start);

        Assert.Contains("size unknown", text);
        Assert.Contains("shown not reported", text);
        Assert.Contains("render lag not reported", text);
        Assert.Contains("in 0 fps", text);
    }
}
