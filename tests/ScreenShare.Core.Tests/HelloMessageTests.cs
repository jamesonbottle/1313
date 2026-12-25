using System.Text;
using ScreenShare.Core.Protocol;
using ScreenShare.Core.Video;
using Xunit;

namespace ScreenShare.Core.Tests;

public class HelloMessageTests
{
    private const string NonceHex = "000102030405060708090a0b0c0d0e0f";

    // Valid Hello with one field replaced by raw JSON text; null removes the field.
    private static byte[] WithField(string field, string? rawJson)
    {
        var fields = new Dictionary<string, string>
        {
            ["proto"] = "2",
            ["name"] = "\"Pixel 9\"",
            ["videoCodec"] = "\"h264\"",
            ["width"] = "1920",
            ["height"] = "1080",
            ["fps"] = "30",
            ["input"] = "false",
            ["nonce"] = $"\"{NonceHex}\"",
        };
        if (rawJson is null)
        {
            fields.Remove(field);
        }
        else
        {
            fields[field] = rawJson;
        }

        var body = string.Join(",", fields.Select(pair => $"\"{pair.Key}\":{pair.Value}"));
        return Encoding.UTF8.GetBytes("{" + body + "}");
    }

    [Theory]
    [InlineData("h264")]
    [InlineData("h265")]
    public void Parse_SpecShape(string codec)
    {
        var json = Encoding.UTF8.GetBytes(
            "{\"proto\":2,\"name\":\"Pixel 9\",\"videoCodec\":\"" + codec + "\",\"width\":1920,\"height\":1080,"
            + "\"fps\":30,\"input\":false,\"nonce\":\"" + NonceHex + "\"}");

        var hello = HelloMessage.Parse(json);

        Assert.Equal("Pixel 9", hello.Name);
        Assert.Equal(new VideoFormat(TestVideo.Codec(codec), 1920, 1080, 30), hello.Video);
        Assert.False(hello.Input);
        Assert.Equal(Convert.FromHexString(NonceHex), hello.Nonce);
        Assert.Null(hello.Audio);
    }

    [Theory]
    [InlineData("h264")]
    [InlineData("h265")]
    public void Serialize_ThenParse_RoundTrips(string codec)
    {
        var original = new HelloMessage(
            "Galaxy S25",
            new VideoFormat(TestVideo.Codec(codec), 1080, 2340, 60),
            true,
            Convert.FromHexString(NonceHex),
            new AudioFormat(48000, 2, 192000, AudioCodec.Opus));

        var parsed = HelloMessage.Parse(original.Serialize());

        Assert.Equal(original.Name, parsed.Name);
        Assert.Equal(original.Video, parsed.Video);
        Assert.True(parsed.Input);
        Assert.Equal(original.Nonce, parsed.Nonce);
        Assert.Equal(original.Audio, parsed.Audio);
    }

    [Fact]
    public void Serialize_WritesProtoCodecAndLowercaseNonce()
    {
        var hello = new HelloMessage(
            "P",
            new VideoFormat(VideoCodec.H265, 64, 64, 1),
            false,
            Convert.FromHexString("ABCDEF00000000000000000000000000"),
            null);

        var json = Encoding.UTF8.GetString(hello.Serialize());

        Assert.Contains("\"proto\":2", json);
        Assert.Contains("\"videoCodec\":\"h265\"", json);
        Assert.Contains("\"nonce\":\"abcdef00000000000000000000000000\"", json);
        Assert.DoesNotContain("audio", json);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("3")]
    public void Parse_AnotherProtocolVersion_SaysSo(string proto) =>
        Assert.Throws<ProtocolVersionException>(() => HelloMessage.Parse(WithField("proto", proto)));

    [Fact]
    public void Parse_Version1Hello_IsAnotherVersion_NotABrokenOne() =>
        Assert.Throws<ProtocolVersionException>(() => HelloMessage.Parse(Encoding.UTF8.GetBytes(
            "{\"proto\":1,\"name\":\"Pixel 9\",\"width\":1920,\"height\":1080,\"fps\":30,\"nonce\":\""
            + NonceHex + "\"}")));

    [Fact]
    public void Parse_InputTrue()
    {
        var hello = HelloMessage.Parse(WithField("input", "true"));

        Assert.True(hello.Input);
    }

    [Fact]
    public void Parse_IgnoresUnknownFields()
    {
        var hello = HelloMessage.Parse(WithField("extra", "{\"a\":[1,2]}"));

        Assert.Equal("Pixel 9", hello.Name);
    }

    [Fact]
    public void Parse_AcceptsUppercaseNonce()
    {
        var hello = HelloMessage.Parse(WithField("nonce", $"\"{NonceHex.ToUpperInvariant()}\""));

        Assert.Equal(Convert.FromHexString(NonceHex), hello.Nonce);
    }

    [Theory]
    [InlineData("width", "1")]
    [InlineData("width", "8192")]
    [InlineData("height", "1")]
    [InlineData("height", "8192")]
    [InlineData("fps", "1")]
    [InlineData("fps", "120")]
    public void Parse_AcceptsLimits(string field, string value)
    {
        var hello = HelloMessage.Parse(WithField(field, value));

        Assert.NotNull(hello);
    }

    [Fact]
    public void Parse_AcceptsNameOf64Characters()
    {
        var hello = HelloMessage.Parse(WithField("name", $"\"{new string('a', 64)}\""));

        Assert.Equal(64, hello.Name.Length);
    }

    [Theory]
    [InlineData("proto", null)]
    [InlineData("proto", "\"2\"")]
    [InlineData("name", null)]
    [InlineData("name", "\"\"")]
    [InlineData("name", "\"   \"")]
    [InlineData("name", "\"a\\u0007b\"")]
    [InlineData("name", "\"a\\nb\"")]
    [InlineData("name", "123")]
    [InlineData("videoCodec", null)]
    [InlineData("videoCodec", "\"\"")]
    [InlineData("videoCodec", "\"h266\"")]
    [InlineData("videoCodec", "\"H265\"")]
    [InlineData("videoCodec", "265")]
    [InlineData("width", null)]
    [InlineData("width", "0")]
    [InlineData("width", "-1")]
    [InlineData("width", "8193")]
    [InlineData("width", "1920.5")]
    [InlineData("width", "\"1920\"")]
    [InlineData("height", null)]
    [InlineData("height", "0")]
    [InlineData("height", "8193")]
    [InlineData("fps", null)]
    [InlineData("fps", "0")]
    [InlineData("fps", "121")]
    [InlineData("input", null)]
    [InlineData("input", "1")]
    [InlineData("input", "null")]
    [InlineData("input", "\"true\"")]
    [InlineData("nonce", null)]
    [InlineData("nonce", "\"\"")]
    [InlineData("nonce", "\"0001\"")]
    [InlineData("nonce", "\"000102030405060708090a0b0c0d0e0f00\"")]
    [InlineData("nonce", "\"zz0102030405060708090a0b0c0d0e0f\"")]
    [InlineData("nonce", "12345")]
    public void Parse_RejectsInvalidField(string field, string? rawJson)
    {
        Assert.Throws<InvalidDataException>(() => HelloMessage.Parse(WithField(field, rawJson)));
    }

    [Fact]
    public void Parse_RejectsNameOf65Characters()
    {
        Assert.Throws<InvalidDataException>(
            () => HelloMessage.Parse(WithField("name", $"\"{new string('a', 65)}\"")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("[]")]
    [InlineData("{\"proto\":2")]
    public void Parse_RejectsNonObjectOrBrokenJson(string text)
    {
        Assert.Throws<InvalidDataException>(() => HelloMessage.Parse(Encoding.UTF8.GetBytes(text)));
    }
}
