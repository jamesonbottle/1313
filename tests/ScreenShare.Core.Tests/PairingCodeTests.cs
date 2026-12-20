using ScreenShare.Core.Protocol;
using Xunit;

namespace ScreenShare.Core.Tests;

public class PairingCodeTests
{
    private static byte[] Bytes(int start, int count) =>
        Enumerable.Range(start, count).Select(i => (byte)i).ToArray();

    [Fact]
    public void ProtocolTestVector()
    {
        // PROTOCOL.md: hash 8c38eba5...481d -> 540581
        var code = PairingCode.Compute(Bytes(0x00, 32), Bytes(0xA0, 16));

        Assert.Equal("540581", code);
    }

    [Fact]
    public void DifferentCert_GivesDifferentCode()
    {
        // What a man-in-the-middle with another cert would produce for the same nonce.
        var code = PairingCode.Compute(Bytes(0x01, 32), Bytes(0xA0, 16));

        Assert.Equal("277286", code);
    }

    [Fact]
    public void CodeIsZeroPaddedToSixDigits()
    {
        var nonce = Convert.FromHexString("00ab0000000000000000000000000000");

        var code = PairingCode.Compute(Bytes(0x00, 32), nonce);

        Assert.Equal("000870", code);
    }

    [Theory]
    [InlineData(31, 16)]
    [InlineData(33, 16)]
    [InlineData(32, 15)]
    [InlineData(32, 17)]
    public void WrongInputLength_Throws(int certLength, int nonceLength)
    {
        var cert = new byte[certLength];
        var nonce = new byte[nonceLength];

        Assert.Throws<ArgumentException>(() => PairingCode.Compute(cert, nonce));
    }
}
