using ScreenShare.Core.Video;
using Xunit;

namespace ScreenShare.Core.Tests;

public class VideoCodecTests
{
    [Fact]
    public void WireNamesAndLabels()
    {
        Assert.Same(VideoCodec.H264, VideoCodec.FromWireName("h264"));
        Assert.Same(VideoCodec.H265, VideoCodec.FromWireName("h265"));
        Assert.Null(VideoCodec.FromWireName("H264"));
        Assert.Null(VideoCodec.FromWireName("hevc"));
        Assert.Equal("H.264", VideoCodec.H264.Label);
        Assert.Equal("H.265", VideoCodec.H265.Label);
    }

    [Fact]
    public void RandomAccess_IsAnIdrInH264_AndAnIrapInH265()
    {
        Assert.True(VideoCodec.H264.IsRandomAccess(TestVideo.H264Key));
        Assert.False(VideoCodec.H264.IsRandomAccess(TestVideo.H264Delta));
        Assert.True(VideoCodec.H265.IsRandomAccess(TestVideo.H265Key));
        Assert.False(VideoCodec.H265.IsRandomAccess(TestVideo.H265Delta));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(9, false)]
    [InlineData(15, false)]
    [InlineData(16, true)]
    [InlineData(19, true)]
    [InlineData(20, true)]
    [InlineData(21, true)]
    [InlineData(22, false)]
    [InlineData(32, false)]
    public void H265_IrapTypesAre16To21(int type, bool expected) =>
        Assert.Equal(expected, VideoCodec.H265.IsRandomAccess([0, 0, 1, (byte)(type << 1), 1, 0]));

    [Fact]
    public void ParameterSetsWithoutSlice_AreNotRandomAccess()
    {
        Assert.False(VideoCodec.H264.IsRandomAccess([0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 2]));
        Assert.False(VideoCodec.H265.IsRandomAccess([0, 0, 0, 1, 0x40, 1, 0, 0, 0, 1, 0x42, 1]));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0, 0, 1 })]
    [InlineData(new byte[] { 0x65, 0x26, 0, 0 })]
    public void DataWithoutANalUnit_IsNotRandomAccess(byte[] data)
    {
        Assert.False(VideoCodec.H264.IsRandomAccess(data));
        Assert.False(VideoCodec.H265.IsRandomAccess(data));
    }

    [Theory]
    [InlineData(48, 48, true)]
    [InlineData(4096, 2304, true)]
    [InlineData(1920, 864, true)]
    [InlineData(864, 1920, true)]
    [InlineData(47, 100, false)]
    [InlineData(100, 47, false)]
    [InlineData(4097, 100, false)]
    [InlineData(1080, 2400, false)]
    public void H265_TakesTheSizesOfItsDecoder(int width, int height, bool expected) =>
        Assert.Equal(expected, VideoCodec.H265.CanDecode(width, height));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1080, 2400)]
    [InlineData(8192, 8192)]
    public void H264_TakesEverySizeOfTheProtocol(int width, int height) =>
        Assert.True(VideoCodec.H264.CanDecode(width, height));
}
