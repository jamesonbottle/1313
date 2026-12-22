using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class VideoCodecTests
{
    private const string Nonce = "a0a1a2a3a4a5a6a7a8a9aaabacadaeaf";

    private static byte[] H265Unit(int nalType) => [0, 0, 0, 1, (byte)(nalType << 1), 1, 9];

    private static string Hello(string extra) =>
        $$"""{"proto":1,"name":"P","width":288,"height":640,"fps":30,"nonce":"{{Nonce}}"{{extra}}}""";

    private static HelloMessage Parse(string extra) =>
        HelloMessage.Parse(System.Text.Encoding.UTF8.GetBytes(Hello(extra)));

    [Theory]
    [InlineData(16, true)]
    [InlineData(19, true)]
    [InlineData(20, true)]
    [InlineData(21, true)]
    [InlineData(1, false)]
    [InlineData(15, false)]
    [InlineData(22, false)]
    [InlineData(32, false)]
    public void H265_KeyframesAreTheIrapPictures(int nalType, bool expected)
    {
        Assert.Equal(expected, VideoCodec.H265.IsKeyframe(H265Unit(nalType)));
    }

    [Fact]
    public void H265_FindsTheSliceBehindTheParameterSets()
    {
        byte[] unit = [.. H265Unit(32), .. H265Unit(33), .. H265Unit(34), .. H265Unit(19)];

        Assert.True(VideoCodec.H265.IsKeyframe(unit));
    }

    [Fact]
    public void ATruncatedStartCode_IsNotAKeyframe()
    {
        Assert.False(VideoCodec.H265.IsKeyframe([0, 0, 1]));
        Assert.False(VideoCodec.H264.IsKeyframe([]));
    }

    [Fact]
    public void Parse_UsesTheCodecOfTheSession()
    {
        byte[] payload = [0, 0, 0, 0, 0, 0, 0, 5, .. H265Unit(19)];

        Assert.True(VideoSample.Parse(payload, VideoCodec.H265).Keyframe);
        Assert.False(VideoSample.Parse(payload, VideoCodec.H264).Keyframe);
    }

    [Theory]
    [InlineData("", "H.264")]
    [InlineData(",\"videoCodec\":\"h264\"", "H.264")]
    [InlineData(",\"videoCodec\":\"h265\"", "H.265")]
    public void Hello_NamesTheCodec(string extra, string label)
    {
        Assert.Equal(label, Parse(extra).Video.Label);
    }

    [Theory]
    [InlineData("\"vp9\"")]
    [InlineData("1")]
    [InlineData("null")]
    public void Hello_RejectsAnUnknownCodec(string value)
    {
        Assert.Throws<InvalidDataException>(() => Parse(",\"videoCodec\":" + value));
    }

    [Fact]
    public void Hello_H265_RoundTrips()
    {
        var hello = new HelloMessage("P", 288, 640, 30, false, Convert.FromHexString(Nonce)) { Video = VideoCodec.H265 };

        Assert.Same(VideoCodec.H265, HelloMessage.Parse(hello.Serialize()).Video);
    }
}
