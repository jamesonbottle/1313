using ScreenShare.Core.Net;
using ScreenShare.Core.Protocol;
using ScreenShare.Core.Video;
using Xunit;

namespace ScreenShare.Core.Tests;

public class SessionEndTextTests
{
    private static HelloMessage Hello(VideoCodec codec, int width, int height) =>
        new("Pixel 9", new VideoFormat(codec, width, height, 30), false, new byte[16], null);

    [Fact]
    public void AnOrdinaryEnd_SaysNothing() => Assert.Null(SessionEndText.For(new SessionEnd.Closed()));

    [Fact]
    public void Failures_SayWhatFailed()
    {
        Assert.Contains("capture failed", SessionEndText.For(new SessionEnd.CaptureFailed()));
        Assert.Contains("boom", SessionEndText.For(new SessionEnd.Broken(new IOException("boom"))));
    }

    [Fact]
    public void Refusals_SayWhy()
    {
        Assert.Contains(
            "different versions",
            SessionEndText.For(new SessionEnd.Refused(RejectReason.ProtocolVersion, null)));
        Assert.Contains(
            "no H.265 decoder",
            SessionEndText.For(new SessionEnd.Refused(RejectReason.NoH265Decoder, Hello(VideoCodec.H265, 864, 1920))));

        var size = SessionEndText.For(
            new SessionEnd.Refused(RejectReason.SizeNotDecodable, Hello(VideoCodec.H265, 1080, 2400)));
        Assert.Contains("H.265 at 1080x2400", size);
        Assert.Contains("at most 4096 wide and 2304 high", size);
    }
}
