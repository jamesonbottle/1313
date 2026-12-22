using ScreenShare.Core.Playback;
using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class VideoCodecTests
{
    // One NAL unit with a 4-byte start code. H.265 headers are type << 1.
    private static byte[] Unit(int header) => [0, 0, 0, 1, (byte)header, 1, 2];

    private static readonly byte[] HevcKeyframe = [.. Unit(32 << 1), .. Unit(33 << 1), .. Unit(34 << 1), .. Unit(19 << 1)];

    private static readonly byte[] HevcDelta = Unit(1 << 1);

    [Fact]
    public void HevcKeyframes_AreTheIrapTypes()
    {
        for (var type = 0; type <= 40; type++)
        {
            Assert.Equal(type is >= 16 and <= 21, VideoCodec.H265.IsKeyframe(Unit(type << 1)));
        }
    }

    [Fact]
    public void ParsedSample_UsesItsCodec()
    {
        byte[] payload = [0, 0, 0, 0, 0, 0, 0, 1, .. HevcKeyframe];

        Assert.True(VideoSample.Parse(payload, VideoCodec.H265).Keyframe);
        Assert.False(VideoSample.Parse(payload, VideoCodec.H264).Keyframe);
    }

    [Fact]
    public void Queue_StartsAtAnHevcKeyframe()
    {
        var queue = new FrameQueue();

        queue.Offer(new VideoSample(0, HevcDelta, VideoCodec.H265));
        queue.Offer(new VideoSample(1, HevcKeyframe, VideoCodec.H265));
        queue.Offer(new VideoSample(2, HevcDelta, VideoCodec.H265));

        Assert.Equal(2, queue.Depth);
    }

    [Fact]
    public void Hello_NamesTheCodec_OnlyForHevc()
    {
        var hello = new HelloMessage("P", 288, 640, 30, false, new byte[16]);
        Assert.DoesNotContain("videoCodec", System.Text.Encoding.UTF8.GetString(hello.Serialize()));

        var hevc = hello with { Video = VideoCodec.H265 };
        Assert.Equal(VideoCodec.H265, HelloMessage.Parse(hevc.Serialize()).Video);
    }

    [Theory]
    [InlineData("\"vp9\"")]
    [InlineData("5")]
    public void Hello_RejectsAnUnknownCodec(string value)
    {
        var json = "{\"proto\":1,\"name\":\"P\",\"width\":1,\"height\":1,\"fps\":30," +
            "\"nonce\":\"00000000000000000000000000000000\",\"videoCodec\":" + value + "}";

        Assert.Throws<InvalidDataException>(() => HelloMessage.Parse(System.Text.Encoding.UTF8.GetBytes(json)));
    }
}
