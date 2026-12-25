using ScreenShare.Core.Protocol;
using ScreenShare.Core.Video;
using Xunit;

namespace ScreenShare.Core.Tests;

public class AccessUnitTests
{
    [Theory]
    [InlineData("h264")]
    [InlineData("h265")]
    public void Parse_SplitsPtsAndData_AndMarksRandomAccess(string wireName)
    {
        var codec = TestVideo.Codec(wireName);

        var unit = AccessUnit.Parse(FakePhone.VideoPayload(256, TestVideo.Key(codec)), codec);

        Assert.Equal(256, unit.PtsUs);
        Assert.Equal(TestVideo.Key(codec), unit.Data.ToArray());
        Assert.True(unit.RandomAccess);
    }

    [Fact]
    public void Parse_UsesTheRulesOfTheSessionsCodec()
    {
        var payload = FakePhone.VideoPayload(0, TestVideo.H265Key);

        Assert.False(AccessUnit.Parse(payload, VideoCodec.H264).RandomAccess);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0, 0, 0 })]
    [InlineData(new byte[] { 0x80, 0, 0, 0, 0, 0, 0, 0, 1 })]
    public void Parse_RejectsShortPayloadsAndNegativePts(byte[] payload) =>
        Assert.Throws<InvalidDataException>(() => AccessUnit.Parse(payload, VideoCodec.H264));
}
